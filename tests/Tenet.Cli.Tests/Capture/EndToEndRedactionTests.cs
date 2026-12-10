using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// FR-15 end to end (SPEC.md §8, §10; owner decision 2026-12-10, Gate 1): a transcript and a commit holding a fake secret of
/// every built-in kind of <see cref="RedactionKind"/>, and of <c>redaction.extra_patterns</c>, go through the real capture
/// hooks; no secret value reaches any table or column of the database, the raw database files, any log file, or the hooks'
/// output. Every value is an obviously fake one, built from parts, in the shape the redactor matches.
/// </summary>
public sealed class EndToEndRedactionTests : IDisposable
{
    private const string Config = "version: 1\nredaction:\n  extra_patterns: ['ACME-[0-9]{6}']\n";

    private const string Alphabet = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    // A line of a multi-line secret this long is searched on its own: long enough that only a leak can contain it.
    private const int UniqueLineLength = 16;

    /// <summary>Every kind of SPEC.md §8: the fourteen built-in kinds and <c>extra</c>.</summary>
    private static readonly string[] AllKinds =
    [
        RedactionKind.AnthropicKey, RedactionKind.OpenAiKey, RedactionKind.GoogleKey, RedactionKind.AwsKey,
        RedactionKind.GitHubToken, RedactionKind.SlackToken, RedactionKind.StripeKey, RedactionKind.BearerToken,
        RedactionKind.AuthHeader, RedactionKind.Jwt, RedactionKind.PrivateKey, RedactionKind.ConnectionString,
        RedactionKind.Assignment, RedactionKind.EnvValue, RedactionKind.Extra,
    ];

    private readonly CaptureRepository repository = CaptureRepository.Create(Config);

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose() => repository.Dispose();

    // SPEC.md §10 FR-15: "Every built-in secret kind is redacted in the database, logs, … of an end-to-end test". Rule test
    // files and LLM requests do not exist before Phase 3; Gate 1 judges the database and the logs (owner, 2026-12-10).
    [Fact]
    public async Task FR15_EverySecretKind_ThroughCapture_ReachesNeitherTheDatabaseNorTheLogs()
    {
        var secrets = FakeSecrets();
        Assert.Equal(AllKinds.Order(StringComparer.Ordinal), secrets.Keys.Order(StringComparer.Ordinal));
        var file = Path.Combine(repository.Root, "src", "settings.txt");
        var everyText = string.Join("\n", secrets.Values.Select(secret => secret.Text));

        var lines = new StringBuilder();
        var second = 0;
        foreach (var (_, secret) in secrets)
        {
            lines.Append(SyntheticTranscript.User("Use this:\n" + secret.Text + "\nthanks", second++));
        }

        lines.Append(SyntheticTranscript.Reply("Noted:\n" + everyText, second++));
        lines.Append(SyntheticTranscript.Write(file, everyText + "\n", second++));
        lines.Append(SyntheticTranscript.Edit(file, everyText, "cleaned", second++));
        lines.Append(SyntheticTranscript.Bash("echo '" + secrets[RedactionKind.AwsKey].Value + "' && curl -H \"" + secrets[RedactionKind.AuthHeader].Text + "\" https://example.invalid", second++));

        // Lines the parser skips with a warning: the warning goes to the log, so the log path sees them too.
        lines.Append("{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":" + SyntheticTranscript.Json(everyText) + "\n");
        lines.Append("{\"type\":\"future-kind-" + Filler(4, 0) + "\",\"note\":" + SyntheticTranscript.Json(everyText) + "}\n");
        File.WriteAllText(repository.TranscriptPath, lines.ToString());
        repository.Commit("notes.txt", "rotated\n", "rotate secrets\n\n" + everyText);

        var outputs = new[]
        {
            repository.Hook("claude-code", "session-start", repository.Payload("SessionStart", ",\"source\":\"startup\"")),
            repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse", ",\"tool_name\":\"Write\"")),
            repository.Hook("claude-code", "stop", repository.Payload("Stop", ",\"stop_hook_active\":false")),
            repository.Hook("git", "post-commit", []),
        };

        Assert.All(outputs, output => Assert.Equal(0, output.ExitCode));
        var database = await DumpEveryTableAsync();
        SqliteConnection.ClearAllPools();
        var tenetFiles = ReadEveryFileUnder(Path.Combine(repository.Root, ".tenet"));
        var logs = tenetFiles.Where(entry => entry.Path.Contains(Path.DirectorySeparatorChar + "logs" + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToList();

        // The secrets really went through: every kind left its marker in the database, and the skipped lines were logged.
        Assert.Equal((long)(secrets.Count + 4), await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM commits;"));
        Assert.All(AllKinds, kind => Assert.Contains("[REDACTED:" + kind + "]", database, StringComparison.Ordinal));
        Assert.NotEmpty(logs);
        Assert.Contains(logs, log => Encoding.UTF8.GetString(log.Bytes).Contains("was skipped", StringComparison.Ordinal));

        foreach (var (kind, secret) in secrets)
        {
            foreach (var term in SearchTerms(secret.Value))
            {
                Assert.False(database.Contains(term, StringComparison.Ordinal), $"the {kind} value is in the database as '{term}'");
                foreach (var (path, bytes) in tenetFiles)
                {
                    Assert.False(Contains(bytes, Encoding.UTF8.GetBytes(term)), $"the {kind} value is in {path} as '{term}'");
                }

                Assert.All(outputs, output =>
                {
                    Assert.DoesNotContain(term, output.Stdout, StringComparison.Ordinal);
                    Assert.DoesNotContain(term, output.Stderr, StringComparison.Ordinal);
                });
            }
        }
    }

    /// <summary>
    /// The forms a leaked <paramref name="value"/> could take: as written; JSON-escaped, as in a JSON column
    /// (<c>events.payload_json</c>) or a JSON log line, with both the default and the relaxed encoder; and, for a value of
    /// several lines, each line of at least <see cref="UniqueLineLength"/> characters on its own.
    /// </summary>
    private static IEnumerable<string> SearchTerms(string value) =>
        new[]
        {
            value,
            JsonEncodedText.Encode(value).Value,
            JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value,
        }
        .Concat(value.Split('\n').Where(line => line.Length >= UniqueLineLength))
        .Distinct(StringComparer.Ordinal);

    /// <summary>
    /// One fake secret per kind: <c>Text</c> is how it is written, <c>Value</c> the part the redactor must remove. Each is
    /// built from parts, so no secret-shaped literal sits in the source, and each filler comes from its own pseudo-random
    /// sequence, so no two values share a run of <see cref="UniqueLineLength"/> characters that could make a false match.
    /// </summary>
    private static Dictionary<string, (string Text, string Value)> FakeSecrets()
    {
        static (string, string) Same(string value) => (value, value);
        var privateKeyBody = Filler(64, 11) + "\n" + Filler(40, 12);
        var bearer = Filler(32, 8);
        var header = "hdr" + Filler(24, 9);
        var password = "pw" + Filler(14, 13);
        var assigned = "v" + Filler(12, 14);
        var envValue = "env" + Filler(12, 15) + ".internal";
        return new Dictionary<string, (string Text, string Value)>
        {
            [RedactionKind.AnthropicKey] = Same("sk-" + "ant-" + "api03-" + Filler(40, 1)),
            [RedactionKind.OpenAiKey] = Same("sk-" + "proj-" + Filler(48, 2)),
            [RedactionKind.GoogleKey] = Same("AI" + "za" + Filler(35, 3)),
            [RedactionKind.AwsKey] = Same("AK" + "IA" + "FAKE" + "TEST" + "KEYQ" + "QQQQ"),
            [RedactionKind.GitHubToken] = Same("gh" + "p_" + Filler(36, 5)),
            [RedactionKind.SlackToken] = Same("xo" + "xb-" + "1234567890-" + Filler(24, 6)),
            [RedactionKind.StripeKey] = Same("sk" + "_test_" + Filler(24, 7)),
            [RedactionKind.BearerToken] = ("Authorization: Bearer " + bearer, bearer),
            [RedactionKind.AuthHeader] = ("X-Api-Key: " + header, header),
            [RedactionKind.Jwt] = Same("ey" + "J" + Filler(20, 10) + ".ey" + "J" + Filler(30, 16) + "." + Filler(40, 17)),
            [RedactionKind.PrivateKey] = (Dashes("BEGIN RSA " + "PRIVATE KEY") + "\n" + privateKeyBody + "\n" + Dashes("END RSA " + "PRIVATE KEY"), privateKeyBody),
            [RedactionKind.ConnectionString] = ("postgres://app:" + password + "@db.example.invalid:5432/main", password),
            [RedactionKind.Assignment] = ("db_password = \"" + assigned + "\"", assigned),
            [RedactionKind.EnvValue] = ("DB_PASS=" + envValue, envValue),
            [RedactionKind.Extra] = Same("ACME-" + "482913"),
        };
    }

    /// <summary>
    /// Every value of every column of every row of every table of the database, as text (a BLOB read as UTF-8), to search
    /// for a secret.
    /// </summary>
    private async Task<string> DumpEveryTableAsync()
    {
        var text = new StringBuilder();
        await using var connection = await repository.Connections.OpenAsync(Token);
        var tables = new List<string>();
        await using (var list = connection.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            await using var reader = await list.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.Contains("events", tables);
        foreach (var table in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\";";
            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    var value = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    text.Append(value is byte[] blob ? Encoding.UTF8.GetString(blob) : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture))
                        .Append('\n');
                }
            }
        }

        return text.ToString();
    }

    /// <summary>The bytes of every file under <paramref name="folder"/>: the database, its WAL and shared-memory files, and the logs.</summary>
    private static List<(string Path, byte[] Bytes)> ReadEveryFileUnder(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(path =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                return (path, copy.ToArray());
            })
            .ToList();

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

    /// <summary>
    /// <paramref name="length"/> letters and digits from a fixed pseudo-random sequence of its own per
    /// <paramref name="seed"/> (Knuth's 64-bit linear congruential generator), so the values are the same in every run
    /// but, unlike rotations of one alphabet, no two seeds give text with a long run in common.
    /// </summary>
    private static string Filler(int length, int seed) =>
        string.Create(length, seed, static (span, start) =>
        {
            var state = (ulong)start * 0x9E3779B97F4A7C15UL;
            for (var i = 0; i < span.Length; i++)
            {
                state = (state * 6364136223846793005UL) + 1442695040888963407UL;
                span[i] = Alphabet[(int)((state >> 33) % (ulong)Alphabet.Length)];
            }
        });

    private static string Dashes(string label) => "-----" + label + "-----";
}
