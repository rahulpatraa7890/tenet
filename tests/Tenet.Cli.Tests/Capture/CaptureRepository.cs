using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// A throw-away git repository with <c>.tenet/config.yml</c> and one commit, and a fake Claude Code transcript folder
/// beside it, never the real home or Claude folder (R-TEST-4). Runs hooks through the slim composition root.
/// </summary>
internal sealed class CaptureRepository : IDisposable
{
    public const string SessionId = "8506cba0-dc2b-4887-9581-6f49ac931a35";

    // How often a hook call that stopped early is made again (see Hook).
    private const int Attempts = 5;

    private static readonly TimeSpan WorkBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WatchdogLimit = TimeSpan.FromSeconds(30);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "tenet-tests-capture-" + Guid.NewGuid().ToString("N"));

    private CaptureRepository()
    {
        Root = Directory.CreateDirectory(Path.Combine(folder, "repo")).FullName;
        TranscriptPath = Path.Combine(
            Directory.CreateDirectory(Path.Combine(folder, "claude", "projects", "repo")).FullName, SessionId + ".jsonl");
    }

    public string Root { get; }

    public string TranscriptPath { get; }

    public string DatabasePath => Path.Combine(Root, ".tenet", "tenet.db");

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A repository with one commit (none when <paramref name="withCommit"/> is false); <paramref name="config"/> is written to
    /// .tenet/config.yml unless null.
    /// </summary>
    public static CaptureRepository Create(string? config = "version: 1\n", bool withCommit = true)
    {
        var repository = new CaptureRepository();
        repository.Git("init", "--quiet");
        if (config is not null)
        {
            Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet"));
            File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), config);
        }

        if (withCommit)
        {
            repository.Commit("README.md", "# demo\n", "first commit");
        }

        return repository;
    }

    /// <summary>Writes a file and commits it; returns the new sha.</summary>
    public string Commit(string relativePath, string content, string message)
    {
        File.WriteAllText(Path.Combine(Root, relativePath), content);
        Git("add", "--", relativePath);
        Git("commit", "--quiet", "-m", message);
        return Git("rev-parse", "HEAD").Trim();
    }

    /// <summary>The fixture transcript of tests/fixtures/claude-code with its paths moved into this repository.</summary>
    public void WriteFixtureTranscript(string name = "var-to-let-correction.jsonl")
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "claude-code", name));
        var escapedRoot = JsonEncodedText.Encode(Root, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
        File.WriteAllText(TranscriptPath, text.Replace(@"C:\\work\\demo", escapedRoot, StringComparison.Ordinal));
    }

    public void AppendTranscript(string line) => File.AppendAllText(TranscriptPath, line + "\n");

    /// <summary>A Claude Code payload for this session, with <paramref name="extra"/> JSON members added.</summary>
    public byte[] Payload(string hookEventName, string extra = "") =>
        Encoding.UTF8.GetBytes(
            "{\"session_id\":\"" + SessionId + "\",\"transcript_path\":" + Json(TranscriptPath) + ",\"cwd\":" + Json(Root)
            + ",\"hook_event_name\":\"" + hookEventName + "\"" + extra + "}");

    /// <summary>
    /// The real payload fixture <paramref name="name"/> of tests/fixtures/claude-code-hooks, every other field as recorded,
    /// with this session, transcript and repository in place of the recorded ones; <paramref name="change"/> may edit it.
    /// </summary>
    public byte[] FixturePayload(string name, Action<System.Text.Json.Nodes.JsonObject>? change = null)
    {
        var payload = System.Text.Json.Nodes.JsonNode.Parse(ClaudeCodeHookFixtures.Read(name))!.AsObject();
        payload["session_id"] = SessionId;
        payload["transcript_path"] = TranscriptPath;
        payload["cwd"] = Root;
        change?.Invoke(payload);
        return Encoding.UTF8.GetBytes(payload.ToJsonString());
    }

    /// <summary>
    /// Runs <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> in process with <paramref name="payload"/> on stdin. A hook runs git
    /// within its 2 s budget, so on a slow or loaded machine it may stop early and fail open (SPEC.md §3.3, §4.2); in use
    /// the next hook call or <c>tenet sync</c> then catches up, and every capture step is idempotent. These tests check
    /// what capture stores, not timing, so a call that stopped early (budget or lock) is repeated, as the next call would
    /// be, up to <see cref="Attempts"/> times. Tests of those outcomes pass <paramref name="repeatWhenStopped"/> false.
    /// </summary>
    public (int ExitCode, string Stdout, string Stderr) Hook(
        string tool, string hookEvent, byte[] payload, string? workingDirectory = null, bool repeatWhenStopped = true)
    {
        var result = HookOnce(tool, hookEvent, payload, workingDirectory);
        for (var attempt = 1; repeatWhenStopped && attempt < Attempts && StoppedEarly(result.Stderr); attempt++)
        {
            result = HookOnce(tool, hookEvent, payload, workingDirectory);
        }

        return result;
    }

    private static bool StoppedEarly(string stderr) =>
        stderr.Contains("did not finish within", StringComparison.Ordinal) || stderr.Contains("locked", StringComparison.Ordinal);

    private (int ExitCode, string Stdout, string Stderr) HookOnce(string tool, string hookEvent, byte[] payload, string? workingDirectory)
    {
        using var stdin = new MemoryStream(payload);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = HookCompositionRoot.Run(
            ["hook", tool, hookEvent], WorkBudget, WatchdogLimit, () => stdin, stdout, stderr, () => workingDirectory ?? Root);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    public ISqliteConnectionFactory Connections => new SqliteConnectionFactory(DatabasePath);

    /// <summary>Registers this session straight in the (already created) database, as a first hook call would.</summary>
    public async Task RegisterSessionAsync()
    {
        var added = await new SqliteSessionStore(Connections).AddAsync(
            new NewSession(SessionId, AiTool.ClaudeCode, Redactor.Create([]).Value.Redact("unknown"), TranscriptPath, DateTimeOffset.UnixEpoch),
            Token);
        Assert.True(added.IsSuccess && added.Value, "the session was not registered");
    }

    public async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = await Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }

    /// <summary>Every text value of every row of the capture tables, to search for a secret.</summary>
    public async Task<string> DumpAsync()
    {
        var text = new StringBuilder();
        await using var connection = await Connections.OpenAsync(Token);
        foreach (var table in new[] { "sessions", "events", "ai_edits", "commits" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table};";
            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    text.Append(reader.IsDBNull(i) ? string.Empty : reader.GetValue(i).ToString()).Append('\n');
                }
            }
        }

        return text.ToString();
    }

    /// <summary>Runs git in the repository (test set-up only) and returns stdout; a failure fails the test.</summary>
    public string Git(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-C", Root }.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("git did not start.");
        var output = process.StandardOutput.ReadToEndAsync(Token);
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)}: {error}");
        return output.Result;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        // git marks its object files read-only, which Directory.Delete refuses on Windows.
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(folder, recursive: true);
    }

    private static string Json(string value) => "\"" + JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
}
