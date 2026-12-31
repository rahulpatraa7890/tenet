using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;
using static Tenet.Cli.Tests.Capture.SyntheticTranscript;

namespace Tenet.Cli.Tests.CrossPlatform;

/// <summary>
/// R-TEST-10, T4.13: the hooks <c>tenet init</c> writes, run the way they run on a developer's machine. The native AOT
/// <c>tenet</c> is installed in a folder whose path has spaces and found on the PATH; the repository, the transcript and
/// an edited file have spaces in their paths too; the repository is a CRLF checkout (<c>core.autocrlf=true</c>, its
/// committed files with CRLF line ends). Each test runs once per shell: bash (Git Bash on Windows), PowerShell 7 and
/// Windows PowerShell, which skips on macOS and Linux.
/// </summary>
/// <remarks>
/// The commands come from the files <c>tenet init</c> wrote, never from the test: the Claude Code commands from
/// <c>.claude/settings.json</c> (SPEC.md §3.2: a bare <c>tenet hook …</c> that works in any shell), the git hooks from
/// <c>.git/hooks</c>, which git runs with its own sh whatever shell started it. The tests run the real program within
/// its real 2 s budget, so they are HookProcess tests (DECISIONS G1-b, G1-e).
/// </remarks>
[Trait("Category", HookProcessCollection.Category)]
[Collection(HookProcessCollection.Name)]
public sealed class ShellHookProcessTests(SpacedInstall install) : IClassFixture<SpacedInstall>, IDisposable
{
    private const string SessionId = "6f1c2a4e-3b5d-4c7e-9f80-1a2b3c4d5e6f";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);

    private readonly string root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "tenet tests shells " + Guid.NewGuid().ToString("N"))).FullName;

    private string Repository => Path.Combine(root, "my repo");

    private string UserConfig => Path.Combine(root, "user config");

    private string TranscriptPath => Path.Combine(root, "claude data", "projects", "my repo", SessionId + ".jsonl");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        // git marks its object files read-only, which Directory.Delete refuses on Windows.
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(root, recursive: true);
    }

    // SPEC.md §10 FR-1 through each shell: session-start, post-tool-use and stop, as init wrote them, capture the session.
    [Theory]
    [MemberData(nameof(HookShell.All), MemberType = typeof(HookShell))]
    public async Task FR01_ClaudeCodeHookCommandsFromInit_RunInTheShell_CaptureTheSession(string shellName)
    {
        var shell = HookShell.Find(shellName);
        await InitAsync(shell);
        var file = Path.Combine(Repository, "src", "my file.ts");
        Directory.CreateDirectory(Path.GetDirectoryName(TranscriptPath)!);
        File.WriteAllText(TranscriptPath, User("Create src/my file.ts with var.", 1) + Write(file, "var total = 0;\n", 2));

        var sessionStart = await RunAsync(shell, ClaudeCodeCommand("SessionStart"), Payload("SessionStart", ",\"source\":\"startup\""));
        File.AppendAllText(TranscriptPath, User("Use let, not var.", 3) + Edit(file, "var total = 0;", "let total = 0;", 4));
        var postToolUse = await RunAsync(
            shell,
            ClaudeCodeCommand("PostToolUse"),
            Payload("PostToolUse", ",\"tool_name\":\"Edit\",\"tool_input\":{\"file_path\":" + Json(file) + "}"));
        File.AppendAllText(TranscriptPath, Reply("Done.", 5));
        var stop = await RunAsync(shell, ClaudeCodeCommand("Stop"), Payload("Stop", ",\"stop_hook_active\":false"));

        Assert.Equal((0, "", ""), sessionStart);
        Assert.Equal((0, "", ""), postToolUse);
        Assert.Equal((0, "", ""), stop);
        Assert.Equal(2L, await ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
        Assert.Equal("src/my file.ts", await ScalarAsync("SELECT DISTINCT file FROM ai_edits;"));
        Assert.Equal(TranscriptPath, await ScalarAsync("SELECT transcript_path FROM sessions;"));
        Assert.Equal("ended", await ScalarAsync("SELECT status FROM sessions;"));
    }

    // SPEC.md §7.11: init writes the git hooks with LF line ends in a CRLF checkout, and a commit started from each shell
    // runs them: pre-commit passes quietly and post-commit records the commit with its file whose path has a space.
    [Theory]
    [MemberData(nameof(HookShell.All), MemberType = typeof(HookShell))]
    public async Task FR16_GitHooksFromInit_AreLfScripts_AndRunTheRealTenet_OnACommitFromTheShell(string shellName)
    {
        var shell = HookShell.Find(shellName);
        await InitAsync(shell);
        Directory.CreateDirectory(Path.Combine(Repository, "src"));
        File.WriteAllText(Path.Combine(Repository, "src", "my file.ts"), "let total = 0;\r\n");
        await GitAsync("add", "--all");

        var commit = await RunAsync(shell, "git commit --quiet -m tenet-test", []);

        foreach (var hook in new[] { "pre-commit", "post-commit" })
        {
            var script = File.ReadAllBytes(Path.Combine(Repository, ".git", "hooks", hook));
            Assert.StartsWith("#!/bin/sh\n", Encoding.UTF8.GetString(script), StringComparison.Ordinal);
            Assert.DoesNotContain((byte)'\r', script);
        }

        Assert.Equal((0, "", ""), commit);
        var head = (await GitAsync("rev-parse", "HEAD")).Trim();
        var files = await ScalarAsync($"SELECT files_json FROM commits WHERE sha = '{head}';");
        Assert.Contains("src/my file.ts", Assert.IsType<string>(files), StringComparison.Ordinal);
    }

    // The repository as a Windows clone with core.autocrlf=true has it: committed files with CRLF line ends, one commit,
    // then `tenet init` run in the shell, which must leave the CRLF config alone and exit 0.
    private async Task InitAsync(HookShell shell)
    {
        Directory.CreateDirectory(Repository);
        await GitAsync("init", "--quiet");
        await GitAsync("config", "core.autocrlf", "true");
        Directory.CreateDirectory(Path.Combine(Repository, ".tenet"));

        // learning.auto is off: the real stop and post-commit hooks must not start a real `tenet learn` (R-TEST-4).
        File.WriteAllText(Path.Combine(Repository, ".tenet", "config.yml"), "version: 1\r\nlearning:\r\n  auto: false\r\n");
        File.WriteAllText(Path.Combine(Repository, "README.md"), "# demo\r\n");
        await GitAsync("add", "--all");
        await GitAsync("commit", "--quiet", "-m", "first commit");

        var init = await RunAsync(shell, "tenet init", []);

        Assert.True(init.ExitCode == 0, $"tenet init: exit {init.ExitCode}\n{init.Stdout}\n{init.Stderr}");
    }

    // The command init wrote into .claude/settings.json for the Claude Code event; exactly one runs Tenet.
    private string ClaudeCodeCommand(string claudeEvent)
    {
        using var settings = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Repository, ".claude", "settings.json")));
        var commands = settings.RootElement.GetProperty("hooks").GetProperty(claudeEvent).EnumerateArray()
            .SelectMany(group => group.GetProperty("hooks").EnumerateArray())
            .Select(hook => hook.GetProperty("command").GetString()!)
            .Where(command => command.StartsWith("tenet ", StringComparison.Ordinal))
            .ToList();
        return Assert.Single(commands);
    }

    private byte[] Payload(string hookEventName, string extra) =>
        Encoding.UTF8.GetBytes(
            "{\"session_id\":\"" + SessionId + "\",\"transcript_path\":" + Json(TranscriptPath) + ",\"cwd\":" + Json(Repository)
            + ",\"hook_event_name\":\"" + hookEventName + "\"" + extra + "}");

    // Runs the command line in the shell, in the repository, with the spaced install first on the PATH and the user
    // config folders pointed at the test's own folder (R-TEST-4), and the payload on stdin.
    private async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(HookShell shell, string command, byte[] payload)
    {
        var startInfo = shell.Start(command, Repository);
        startInfo.Environment["PATH"] = install.Folder() + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        startInfo.Environment["APPDATA"] = UserConfig;
        startInfo.Environment["XDG_CONFIG_HOME"] = UserConfig;
        startInfo.Environment["HOME"] = UserConfig;

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("the shell did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(ProcessTimeout);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.BaseStream.WriteAsync(payload, timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            // A hung shell (and the tenet or git it started) must not outlive the test.
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private async Task<string> GitAsync(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-C", Repository }.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("git did not start.");
        var output = process.StandardOutput.ReadToEndAsync(Token);
        var error = process.StandardError.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)}: {await error}");
        return await output;
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = await new SqliteConnectionFactory(Path.Combine(Repository, ".tenet", "tenet.db")).OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }
}
