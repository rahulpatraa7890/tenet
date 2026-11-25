using System.Diagnostics;
using System.Text;

namespace Tenet.Cli.Tests;

/// <summary>
/// The slim composition root of <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> (R-PAT-11, R-PERF-1): it picks the tool's adapter
/// and fails open on anything it cannot use (SPEC.md §4.2). The events do no work yet (capture comes in T1.13).
/// </summary>
public sealed class HookCompositionRootTests
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(new[] { "hook" }, true)]
    [InlineData(new[] { "hook", "git", "post-commit" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--version" }, false)]
    [InlineData(new[] { "Hook", "git", "post-commit" }, false)]
    [InlineData(new[] { "check", "hook" }, false)]
    public void Handles_OnlyTheHookVerb(string[] args, bool expected) => Assert.Equal(expected, HookCompositionRoot.Handles(args));

    [Theory]
    [InlineData("session-start", "SessionStart.json")]
    [InlineData("post-tool-use", "PostToolUse.json")]
    [InlineData("stop", "Stop.json")]
    public async Task ClaudeCodeEvent_WithARealPayload_ExitsZero_WithNoOutput(string hookEvent, string fixture)
    {
        var result = await RunAsync(["hook", "claude-code", hookEvent], File.ReadAllBytes(FixturePath(fixture)));

        Assert.Equal((0, "", ""), result);
    }

    [Theory]
    [InlineData("pre-commit")]
    [InlineData("post-commit")]
    public async Task GitEvent_ExitsZero_WithNoOutput(string hookEvent)
    {
        var result = await RunAsync(["hook", "git", hookEvent], []);

        Assert.Equal((0, "", ""), result);
    }

    // SPEC.md §4.2: a Claude Code hook fails open with exit 1 (non-blocking) and a one-line warning on stderr.
    [Theory]
    [InlineData(new[] { "hook", "claude-code", "stop" }, "not json")]
    [InlineData(new[] { "hook", "claude-code", "no-such-event" }, "{}")]
    [InlineData(new[] { "hook", "claude-code" }, "{}")]
    [InlineData(new[] { "hook", "claude-code", "stop", "extra" }, "{}")]
    public async Task ClaudeCode_UnusableCall_FailsOpen(string[] args, string payload)
    {
        var (exitCode, stdout, stderr) = await RunAsync(args, Encoding.UTF8.GetBytes(payload));

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        AssertOneLineWarning(stderr);
    }

    // A hook config written by a newer Tenet may name a tool this build does not know. Exit 0 is the one code no
    // tool treats as "block" (Cursor denies on exit 2), so the AI tool and the commit always continue.
    [Theory]
    [InlineData("hook")]
    [InlineData("hook cursor after-edit")]
    [InlineData("hook SECRET-MARKER stop")]
    public async Task UnknownTool_FailsOpen_WithExitZero(string commandLine)
    {
        var (exitCode, stdout, stderr) = await RunAsync(commandLine.Split(' '), []);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stdout);
        AssertOneLineWarning(stderr);
        Assert.DoesNotContain("SECRET-MARKER", stderr, StringComparison.Ordinal);
    }

    // The real executable: Program sends `hook` to the slim root, and the exit code reaches the calling tool.
    [Theory]
    [InlineData(new[] { "hook", "claude-code", "stop" }, "not json", 1)]
    [InlineData(new[] { "hook", "git", "post-commit" }, "", 0)]
    public async Task TenetExecutable_HookCall_ExitsWithTheAdaptersCode(string[] args, string payload, int expectedExitCode)
    {
        var startInfo = new ProcessStartInfo(TenetExecutable())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("tenet did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(ProcessTimeout);
        await process.StandardInput.WriteAsync(payload.AsMemory(), timeout.Token);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);

        Assert.Equal(expectedExitCode, process.ExitCode);
        Assert.Equal("", await output);
        if (expectedExitCode != 0)
        {
            AssertOneLineWarning(await error);
        }
    }

    private static void AssertOneLineWarning(string stderr)
    {
        Assert.StartsWith("tenet: ", stderr, StringComparison.Ordinal);
        Assert.EndsWith("\n", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', stderr.TrimEnd('\n', '\r'));
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(string[] args, byte[] payload)
    {
        using var stdin = new MemoryStream(payload);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await HookCompositionRoot.RunAsync(args, stdin, stdout, stderr, Path.GetTempPath(), Token);

        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private static string FixturePath(string name) =>
        Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "claude-code-hooks", name);

    private static string TenetExecutable()
    {
        var name = OperatingSystem.IsWindows() ? "tenet.exe" : "tenet";
        var path = Path.Combine(AppContext.BaseDirectory, name);
        Assert.True(File.Exists(path), $"{name} not found next to the tests in {AppContext.BaseDirectory}.");
        return path;
    }
}
