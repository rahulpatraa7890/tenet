using System.Text;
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
            Assert.False(database.Contains(secret.Value, StringComparison.Ordinal), $"the {kind} value is in the database");
            foreach (var (path, bytes) in tenetFiles)
            {
                Assert.False(Contains(bytes, Encoding.UTF8.GetBytes(secret.Value)), $"the {kind} value is in {path}");
            }

            Assert.All(outputs, output =>
            {
                Assert.DoesNotContain(secret.Value, output.Stdout, StringComparison.Ordinal);
                Assert.DoesNotContain(secret.Value, output.Stderr, StringComparison.Ordinal);
            });
        }
    }

    /// <summary>
    /// One fake secret per kind: <c>Text</c> is how it is written, <c>Value</c> the part the redactor must remove. Each is
    /// built from parts, so no secret-shaped literal sits in the source, and each uses its own filler, so no two share text.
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

    /// <summary>Every text value of every row of every table of the database, to search for a secret.</summary>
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
                    text.Append(reader.IsDBNull(i) ? string.Empty : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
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

    private static string Filler(int length, int seed) =>
        string.Create(length, seed, static (span, start) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[((start * 7) + i) % Alphabet.Length];
            }
        });

    private static string Dashes(string label) => "-----" + label + "-----";
}
