using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// A throw-away git repository with <c>.tenet/config.yml</c> and one commit, and a fake Claude Code transcript folder
/// beside it, never the real home or Claude folder (R-TEST-4). Runs hooks through the slim composition root.
/// </summary>
internal sealed class CaptureRepository : IDisposable
{
    public const string SessionId = "8506cba0-dc2b-4887-9581-6f49ac931a35";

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

    /// <summary>A repository with one commit; <paramref name="config"/> is written to .tenet/config.yml unless null.</summary>
    public static CaptureRepository Create(string? config = "version: 1\n")
    {
        var repository = new CaptureRepository();
        repository.Git("init", "--quiet");
        if (config is not null)
        {
            Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet"));
            File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), config);
        }

        repository.Commit("README.md", "# demo\n", "first commit");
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

    /// <summary>Runs <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> in process with <paramref name="payload"/> on stdin.</summary>
    public (int ExitCode, string Stdout, string Stderr) Hook(string tool, string hookEvent, byte[] payload, string? workingDirectory = null)
    {
        using var stdin = new MemoryStream(payload);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = HookCompositionRoot.Run(
            ["hook", tool, hookEvent], WorkBudget, WatchdogLimit, () => stdin, stdout, stderr, () => workingDirectory ?? Root);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    public ISqliteConnectionFactory Connections => new SqliteConnectionFactory(DatabasePath);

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
