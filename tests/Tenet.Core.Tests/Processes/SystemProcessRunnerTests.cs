using System.Diagnostics;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

// Integration tests against the real git, which is installed everywhere Tenet runs. Long-running processes are git
// shell aliases ("!sleep ..."), which also give git a child process tree (sh, sleep) to kill.
[Trait("Category", "Integration")]
public sealed class SystemProcessRunnerTests
{
    private const string Git = "git";
    private static readonly TimeSpan GenerousLimit = TimeSpan.FromSeconds(10);

    private readonly SystemProcessRunner runner = new();

    [Fact]
    public async Task SuccessfulProcess_ReturnsExitCodeZeroAndStdout()
    {
        var result = await runner.RunAsync(new ProcessRequest(Git, ["--version"]), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.ExitCode);
        Assert.StartsWith("git version", result.Value.StandardOutput, StringComparison.Ordinal);
    }

    // A non-zero exit code is the process's answer, not a runner failure; the caller (e.g. GitClient) decides.
    [Fact]
    public async Task FailingProcess_ReturnsItsExitCodeAndStderr()
    {
        var request = new ProcessRequest(Git, ["tenet-no-such-command"]);

        var result = await runner.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.NotEqual(0, result.Value.ExitCode);
        Assert.Contains("tenet-no-such-command", result.Value.StandardError, StringComparison.Ordinal);
    }

    // R-AOT-5: each argument reaches the process as one argument, exactly as given; nothing is interpreted by a shell.
    [Fact]
    public async Task Arguments_ArePassedExactlyNeverThroughAShell()
    {
        string[] arguments = ["a b", "c\"d", "; echo $(whoami) | more", "trailing\\"];
        var request = new ProcessRequest(Git, ["rev-parse", "--sq-quote", .. arguments]);

        var result = await runner.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(" 'a b' 'c\"d' '; echo $(whoami) | more' 'trailing\\'", result.Value.StandardOutput.TrimEnd('\n'));
    }

    // The child never reads Tenet's own stdin (in a hook that is the AI tool's payload) and never waits for input.
    [Fact]
    public async Task Stdin_IsClosedSoAProcessReadingItSeesNoInput()
    {
        const string HashOfEmptyContent = "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";
        var request = new ProcessRequest(Git, ["hash-object", "--stdin"]);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(GenerousLimit);

        var result = await runner.RunAsync(request, limit.Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(HashOfEmptyContent, result.Value.StandardOutput.Trim());
    }

    [Fact]
    public async Task MissingExecutable_IsAProcessStartFailure()
    {
        var request = new ProcessRequest("tenet-no-such-executable-" + Guid.NewGuid().ToString("N"), ["--version"]);

        var result = await runner.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessStartFailed, result.Error.Code);
        Assert.Contains("tenet-no-such-executable-", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancellation_StopsALongProcessAndThrows()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        caller.CancelAfter(TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(Sleep(30), caller.Token));

        Assert.True(stopwatch.Elapsed < GenerousLimit, $"Cancellation took {stopwatch.Elapsed}.");
    }

    // Killing only git would leave its shell running; the whole process tree must go.
    [Fact]
    public async Task Cancellation_KillsChildProcessesToo()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N")));
        try
        {
            var started = Path.Combine(folder.FullName, "started");
            var finished = Path.Combine(folder.FullName, "finished");
            var script = $"!echo > '{ShellPath(started)}'; sleep 2; echo > '{ShellPath(finished)}'";
            var request = new ProcessRequest(Git, ["-c", "alias.tenet-test-wait=" + script, "tenet-test-wait"]);
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

            var run = runner.RunAsync(request, caller.Token);
            await WaitUntilAsync(() => File.Exists(started));
            await caller.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

            Assert.False(File.Exists(finished), "A child process of the cancelled process kept running.");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WithTimeoutDecorator_ALongProcessIsATimeoutFailure()
    {
        var timed = new TimeoutProcessRunner(runner, TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();

        var result = await timed.RunAsync(Sleep(30), TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
        Assert.True(stopwatch.Elapsed < GenerousLimit, $"The timeout took {stopwatch.Elapsed}.");
    }

    private static ProcessRequest Sleep(int seconds) =>
        new(Git, ["-c", $"alias.tenet-test-sleep=!sleep {seconds}", "tenet-test-sleep"]);

    // git's shell (sh, also on Windows) takes forward slashes.
    private static string ShellPath(string path) => path.Replace('\\', '/');

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(stopwatch.Elapsed < GenerousLimit, "The process did not start in time.");
            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }
    }
}
