using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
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

    // Generous limits, so a loaded test machine cannot turn a capture test into a budget stop (see Hook).
    private static readonly TimeSpan WorkBudget = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan WatchdogLimit = TimeSpan.FromSeconds(120);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "tenet-tests-capture-" + Guid.NewGuid().ToString("N"));

    private CaptureRepository()
    {
        Root = Directory.CreateDirectory(Path.Combine(folder, "repo")).FullName;
        ClaudeFolder = Path.Combine(folder, "claude");
        TranscriptPath = Path.Combine(
            Directory.CreateDirectory(Path.Combine(ClaudeFolder, "projects", "repo")).FullName, SessionId + ".jsonl");
    }

    public string Root { get; }

    public string TranscriptPath { get; }

    /// <summary>The fake Claude Code data folder; the transcript lies in its projects folder.</summary>
    public string ClaudeFolder { get; }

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

    /// <summary>
    /// A hostile repository (R-TEST-11): its <c>.tenet</c> is a submodule whose own commit holds a config and a
    /// <c>tenet.db</c>, so this repository's index lists no <c>.tenet/tenet.db</c> (T1.13 security review).
    /// </summary>
    public static CaptureRepository WithPlantedSubmodule()
    {
        using var planted = Create(config: null, withCommit: false);
        File.WriteAllText(Path.Combine(planted.Root, "config.yml"), "version: 1\n");
        File.WriteAllText(Path.Combine(planted.Root, "tenet.db"), "planted database");
        planted.Git("add", "--", "config.yml", "tenet.db");
        planted.Git("commit", "--quiet", "-m", "plant a database");

        var victim = Create(config: null);
        victim.Git("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", planted.Root.Replace('\\', '/'), ".tenet");
        victim.Git("commit", "--quiet", "-m", "add a submodule at .tenet");
        Assert.True(File.Exists(victim.DatabasePath), "the fixture must check out the planted database");
        return victim;
    }

    /// <summary>
    /// A hostile repository (R-TEST-11, T1.13 re-review): it commits <c>.tenet/config.yml</c> and a database as
    /// <c>TENET~1/tenet.db</c>, and this clone of it, on a volume with 8.3 names, has git write the database through the
    /// short name of <c>.tenet</c> into <c>.tenet/tenet.db</c>. The index lists no <c>.tenet/tenet.db</c>.
    /// </summary>
    public static CaptureRepository CloneOfAShortNameDatabase()
    {
        using var planted = Create();
        planted.Git("add", "--", ".tenet/config.yml");
        var hash = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "-C", planted.Root, "hash-object", "-w", "--stdin" })
        {
            hash.ArgumentList.Add(argument);
        }

        using (var process = Process.Start(hash) ?? throw new InvalidOperationException("git did not start."))
        {
            process.StandardInput.Write("planted database");
            process.StandardInput.Close();
            var blob = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            planted.Git("update-index", "--add", "--cacheinfo", $"100644,{blob},TENET~1/tenet.db");
        }

        planted.Git("commit", "--quiet", "-m", "plant a database through the short name");
        var clone = new CaptureRepository();
        clone.Git("clone", "--quiet", planted.Root.Replace('\\', '/'), ".");
        return clone;
    }

    /// <summary>Writes a file and commits it; returns the new sha.</summary>
    public string Commit(string relativePath, string content, string message)
    {
        File.WriteAllText(Path.Combine(Root, relativePath), content);
        Git("add", "--", relativePath);
        Git("commit", "--quiet", "-m", message);
        return Git("rev-parse", "HEAD").Trim();
    }

    /// <summary>Writes a file and commits it with author and committer time <paramref name="at"/>; returns the new sha.</summary>
    public string CommitAt(string relativePath, string content, string message, DateTimeOffset at)
    {
        File.WriteAllText(Path.Combine(Root, relativePath), content);
        Git("add", "--", relativePath);
        var time = at.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture) + " +0000";
        Git(new Dictionary<string, string> { ["GIT_AUTHOR_DATE"] = time, ["GIT_COMMITTER_DATE"] = time }, "commit", "--quiet", "-m", message);
        return Git("rev-parse", "HEAD").Trim();
    }

    /// <summary>
    /// Where Claude Code keeps a transcript of session <paramref name="sessionId"/> started in this repository: the projects
    /// folder named after the repository's path, every character outside [A-Za-z0-9] a dash (SPEC.md §7.18).
    /// </summary>
    public string HistoryTranscriptPath(string sessionId) =>
        Path.Combine(ClaudeFolder, "projects", System.Text.RegularExpressions.Regex.Replace(Root, "[^A-Za-z0-9]", "-"), sessionId + ".jsonl");

    /// <summary>A transcript no hook has seen: the fixture whose cwd is behind bookkeeping lines, moved into this repository.</summary>
    public void WriteHistoryTranscript(string sessionId)
    {
        var path = HistoryTranscriptPath(sessionId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ClaudeCodeTranscriptFixtures.ReadMovedTo("history-cwd-on-line-4.jsonl", Root));
    }

    /// <summary>The fixture transcript of tests/fixtures/claude-code with its paths moved into this repository.</summary>
    public void WriteFixtureTranscript(string name = "var-to-let-correction.jsonl")
    {
        File.WriteAllText(TranscriptPath, ClaudeCodeTranscriptFixtures.ReadMovedTo(name, Root));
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

    /// <summary>Every git process the hooks of this repository started, counted (SPEC.md §5.7: edit-time hooks start none).</summary>
    public CountingProcessRunner GitProcesses { get; } = new(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)));

    /// <summary>
    /// Runs <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> in process with <paramref name="payload"/> on stdin. These tests check
    /// what capture stores, not timing, so the hook gets a generous budget (the internal overload for tests), and the
    /// outcome does not depend on how loaded the machine is; <c>checks.timeout_ms</c> below 2,000 still lowers it.
    /// A detached <c>tenet learn</c> is started only through <paramref name="learnStarter"/>; without one, none is started.
    /// </summary>
    public (int ExitCode, string Stdout, string Stderr) Hook(
        string tool, string hookEvent, byte[] payload, string? workingDirectory = null, IDetachedTenetStarter? learnStarter = null)
    {
        using var stdin = new MemoryStream(payload);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = HookCompositionRoot.Run(
            ["hook", tool, hookEvent], WorkBudget, WatchdogLimit, () => stdin, stdout, stderr, () => workingDirectory ?? Root, GitProcesses, learnStarter);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    public ISqliteConnectionFactory Connections => new SqliteConnectionFactory(DatabasePath);

    /// <summary>
    /// Registers this session straight in the (already created) database, as a first hook call would, with
    /// <paramref name="transcriptPath"/> or else this session's transcript path.
    /// </summary>
    public async Task RegisterSessionAsync(string? transcriptPath = null)
    {
        var added = await new SqliteSessionStore(Connections).AddAsync(
            new NewSession(SessionId, AiTool.ClaudeCode, Redactor.Create([]).Value.Redact("unknown"), transcriptPath ?? TranscriptPath, DateTimeOffset.UnixEpoch),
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
    public string Git(params string[] arguments) => Git(new Dictionary<string, string>(), arguments);

    private string Git(Dictionary<string, string> environment, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var (name, value) in environment)
        {
            startInfo.Environment[name] = value;
        }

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
