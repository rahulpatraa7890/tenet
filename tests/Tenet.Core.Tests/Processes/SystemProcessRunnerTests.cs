using System.Text;
using System.Diagnostics;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

// Integration tests against the real git, which is installed everywhere Tenet runs. Long-running processes are git
// shell aliases ("!sleep ..."), which also give git a child process tree (sh, sleep) to kill. Every time bound is
// generous: it only has to separate "stopped" from "kept running", never measure speed.
[Trait("Category", "Integration")]
[Collection(ProcessIntegrationCollection.Name)]
public sealed class SystemProcessRunnerTests
{
    private const string Git = "git";
    private const int LongSleepSeconds = 120;
    private const int Plenty = 16 * 1024 * 1024;
    private const int KeptErrorBytes = 64 * 1024;
    private static readonly TimeSpan GenerousLimit = TimeSpan.FromSeconds(30);

    private readonly SystemProcessRunner runner = new();

    [Fact]
    public async Task SuccessfulProcess_ReturnsExitCodeZeroAndStdout()
    {
        var result = await runner.RunAsync(new ProcessRequest(Git, ["--version"], Plenty), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.ExitCode);
        Assert.StartsWith("git version", result.Value.StandardOutput, StringComparison.Ordinal);
    }

    // A non-zero exit code is the process's answer, not a runner failure; the caller (e.g. GitClient) decides.
    [Fact]
    public async Task FailingProcess_ReturnsItsExitCodeAndStderr()
    {
        var request = new ProcessRequest(Git, ["tenet-no-such-command"], Plenty);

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
        var request = new ProcessRequest(Git, ["rev-parse", "--sq-quote", .. arguments], Plenty);

        var result = await runner.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(" 'a b' 'c\"d' '; echo $(whoami) | more' 'trailing\\'", result.Value.StandardOutput.TrimEnd('\n'));
    }

    // The child never reads Tenet's own stdin (in a hook that is the AI tool's payload) and never waits for input.
    [Fact]
    public async Task Stdin_IsClosedSoAProcessReadingItSeesNoInput()
    {
        const string HashOfEmptyContent = "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";
        var request = new ProcessRequest(Git, ["hash-object", "--stdin"], Plenty);

        var result = await runner.RunAsync(request, LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal(HashOfEmptyContent, result.Value.StandardOutput.Trim());
    }

    // git patch-id reads the patch on stdin; the request's bytes reach the child exactly.
    [Fact]
    public async Task StandardInput_IsWrittenToTheChildThenClosed()
    {
        const string HashOfHelloLine = "ce013625030ba8dba906f756967f9e9ca394464a";
        var request = new ProcessRequest(Git, ["hash-object", "--stdin"], Plenty, StandardInput: "hello\n"u8.ToArray());

        var result = await runner.RunAsync(request, LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal(HashOfHelloLine, result.Value.StandardOutput.Trim());
    }

    // ast-grep matches rule globs relative to its working directory, so a request can name one (DECISIONS P3-2).
    [Fact]
    public async Task WorkingDirectory_IsWhereTheChildRuns()
    {
        var docs = Path.Combine(RepositoryRoot.Find(), "docs");
        var request = new ProcessRequest(Git, ["rev-parse", "--show-prefix"], Plenty, WorkingDirectory: docs);

        var result = await runner.RunAsync(request, LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal("docs/", result.Value.StandardOutput.Trim());
    }

    // Input larger than the pipe buffers, echoed back: writing stdin must not wait for the child to stop writing stdout.
    [Fact]
    public async Task LargeStandardInput_EchoedBack_IsReadFullyWithoutDeadlock()
    {
        var input = string.Concat(Enumerable.Repeat("café line\n", 300_000));

        var result = await runner.RunAsync(
            new ProcessRequest(Git, ["-c", "alias.tenet-test-cat=!cat", "tenet-test-cat"], Plenty, StandardInput: Encoding.UTF8.GetBytes(input)),
            LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal(input, result.Value.StandardOutput);
    }

    // Patch ids need git's exact bytes: output that is not valid UTF-8 is also kept byte for byte.
    [Fact]
    public async Task StandardOutputBytes_AreTheRawBytesEvenWhenNotUtf8()
    {
        var result = await runner.RunAsync(Alias("tenet-test-latin1", "!printf 'caf\\351\\n'"), LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal(new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'\n' }, result.Value.StandardOutputBytes.ToArray());
        Assert.Equal("caf�\n", result.Value.StandardOutput);
    }

    // The classic pipe deadlock: a child that fills both pipes blocks forever unless both are read at the same time.
    // stderr is drained to the end but only its first 64 KiB is kept (SPEC.md §6, R-SEC-16).
    [Fact]
    public async Task LargeOutputOnBothStreams_IsReadFullyWithoutDeadlock()
    {
        const int Size = 1_500_000;
        var script = $"!head -c {Size} /dev/zero | tr '\\0' o & head -c {Size} /dev/zero | tr '\\0' e >&2; wait";

        var result = await runner.RunAsync(Alias("tenet-test-big", script), LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal(new string('o', Size), result.Value.StandardOutput);
        Assert.Equal(new string('e', KeptErrorBytes), result.Value.StandardError);
    }

    // R-SEC-16: stdout may hold exactly the request's limit; one byte more is ProcessOutputTooLarge.
    [Theory]
    [InlineData(1000, true)]
    [InlineData(999, false)]
    public async Task StandardOutput_AtTheLimitIsRead_OneByteOverIsTooLarge(int limit, bool accepted)
    {
        var result = await runner.RunAsync(Alias("tenet-test-1000", "!head -c 1000 /dev/zero | tr '\\0' o", limit), LimitedToken());

        Assert.Equal(accepted, result.IsSuccess);
        if (accepted)
        {
            Assert.Equal(new string('o', 1000), result.Value.StandardOutput);
        }
        else
        {
            Assert.Equal(ErrorCode.ProcessOutputTooLarge, result.Error.Code);
        }
    }

    // A child that never stops writing is stopped once it passes the limit, not waited for.
    [Fact]
    public async Task EndlessOutput_IsStoppedAtTheLimit()
    {
        var stopwatch = Stopwatch.StartNew();

        var result = await runner.RunAsync(Alias("tenet-test-yes", "!yes", 64 * 1024), LimitedToken());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessOutputTooLarge, result.Error.Code);
        Assert.True(stopwatch.Elapsed < GenerousLimit, $"Stopping took {stopwatch.Elapsed}.");
    }

    // An orphaned grandchild (its parent subshell has already exited, so the tree kill cannot find it) keeps stderr open
    // while stdout passes the limit: the answer is still ProcessOutputTooLarge at once, not a wait for stderr to end.
    [Fact]
    public async Task OutputTooLarge_WhileAnOrphanHoldsStderr_IsReturnedWithoutWaitingForStderr()
    {
        var script = $"!(sleep {LongSleepSeconds} > /dev/null < /dev/null &); sleep 1; head -c 2000 /dev/zero | tr '\\0' o";
        var stopwatch = Stopwatch.StartNew();

        var result = await runner.RunAsync(Alias("tenet-test-orphan-err", script, 1000), LimitedToken());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessOutputTooLarge, result.Error.Code);
        Assert.True(stopwatch.Elapsed < GenerousLimit, $"Stopping took {stopwatch.Elapsed}.");
    }

    // Endless stderr is drained and dropped past 64 KiB: the run still ends when the child does.
    [Fact]
    public async Task StandardError_OverItsLimit_IsCutNotFailed()
    {
        var result = await runner.RunAsync(Alias("tenet-test-err", "!head -c 200000 /dev/zero | tr '\\0' e >&2; exit 3"), LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value.ExitCode);
        Assert.Equal(new string('e', KeptErrorBytes), result.Value.StandardError);
    }

    [Fact]
    public async Task NonAsciiOutput_IsDecodedAsUtf8()
    {
        var script = "!printf 'caf\\303\\251 \\342\\234\\223'; printf '\\303\\274' >&2";

        var result = await runner.RunAsync(Alias("tenet-test-utf8", script), LimitedToken());

        Assert.True(result.IsSuccess);
        Assert.Equal("café ✓", result.Value.StandardOutput);
        Assert.Equal("ü", result.Value.StandardError);
    }

    [Fact]
    public async Task MissingExecutable_IsAProcessStartFailure()
    {
        var request = new ProcessRequest("tenet-no-such-executable-" + Guid.NewGuid().ToString("N"), ["--version"], Plenty);

        var result = await runner.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessStartFailed, result.Error.Code);
        Assert.Contains("tenet-no-such-executable-", result.Error.Message, StringComparison.Ordinal);
    }

    // A malformed request is a bug in the caller, not an expected failure (R-PAT-9).
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankFileName_IsRejected(string fileName)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => runner.RunAsync(new ProcessRequest(fileName, [], Plenty), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NullFileName_IsRejected()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => runner.RunAsync(new ProcessRequest(null!, [], Plenty), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NullArguments_AreRejected()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => runner.RunAsync(new ProcessRequest(Git, null!, Plenty), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cancellation_StopsALongProcessAndThrows()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        caller.CancelAfter(TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(Sleep(LongSleepSeconds), caller.Token));

        Assert.True(stopwatch.Elapsed < GenerousLimit, $"Cancellation took {stopwatch.Elapsed}.");
    }

    // Git exits at once but a background grandchild keeps stdout open, so the runner is still waiting for output when
    // it is cancelled: killing the already-exited process must not replace the cancellation with another exception.
    [Fact]
    public async Task CancelledAfterTheProcessExited_StillThrowsCancellation()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        caller.CancelAfter(TimeSpan.FromSeconds(2));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runner.RunAsync(Alias("tenet-test-orphan", "!sleep 40 &"), caller.Token));

        Assert.True(stopwatch.Elapsed < GenerousLimit, $"Cancellation took {stopwatch.Elapsed}.");
    }

    // Killing only git would leave its shell running; the whole process tree must go. The shell waits until the test
    // creates the "release" file, then writes "finished". The test releases it only after the cancelled run has
    // returned, so however slow the kill is on a busy machine, the shell cannot finish before it: a shell that is still
    // running sees "release" within a tenth of a second and writes "finished", which the test watches for. A shell that
    // is never released gives up after a minute without writing anything.
    [Fact]
    public async Task Cancellation_KillsChildProcessesToo()
    {
        var watchTime = TimeSpan.FromSeconds(3);
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N")));
        try
        {
            var started = Path.Combine(folder.FullName, "started");
            var release = Path.Combine(folder.FullName, "release");
            var finished = Path.Combine(folder.FullName, "finished");
            var script = $"!echo > '{ShellPath(started)}'; i=0; " +
                $"while [ ! -e '{ShellPath(release)}' ] && [ $i -lt 600 ]; do sleep 0.1; i=$((i + 1)); done; " +
                $"[ -e '{ShellPath(release)}' ] && echo > '{ShellPath(finished)}'";
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

            var run = runner.RunAsync(Alias("tenet-test-wait", script), caller.Token);
            await WaitUntilAsync(() => File.Exists(started), GenerousLimit);
            await caller.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            await File.WriteAllTextAsync(release, string.Empty, TestContext.Current.CancellationToken);
            var releasedAt = Stopwatch.StartNew();
            while (releasedAt.Elapsed < watchTime)
            {
                Assert.False(File.Exists(finished), "A child process of the cancelled process kept running.");
                await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
            }

            Assert.False(File.Exists(finished), "A child process of the cancelled process kept running.");
        }
        finally
        {
            await DeleteFolderAsync(folder);
        }
    }

    [Fact]
    public async Task WithTimeoutDecorator_ALongProcessIsATimeoutFailure()
    {
        var timed = new TimeoutProcessRunner(runner, TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();

        var result = await timed.RunAsync(Sleep(LongSleepSeconds), TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
        Assert.True(stopwatch.Elapsed < GenerousLimit, $"The timeout took {stopwatch.Elapsed}.");
    }

    private static ProcessRequest Sleep(int seconds) => Alias("tenet-test-sleep", $"!sleep {seconds}");

    private static ProcessRequest Alias(string name, string script, int maxOutputBytes = Plenty) =>
        new(Git, ["-c", $"alias.{name}={script}", name], maxOutputBytes);

    // A process that should finish quickly is cancelled (and the test fails) if it hangs instead.
    private static CancellationToken LimitedToken()
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(GenerousLimit);
        return limit.Token;
    }

    // git's shell (sh, also on Windows) takes forward slashes.
    private static string ShellPath(string path) => path.Replace('\\', '/');

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan limit)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(stopwatch.Elapsed < limit, "The process did not start in time.");
            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }
    }

    // A file just closed by a killed process (or opened by a virus scanner) can block deletion for a moment on
    // Windows; cleanup retries briefly instead of failing a test whose assertions already passed.
    private static async Task DeleteFolderAsync(DirectoryInfo folder)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                folder.Delete(recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && attempt < 10)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), CancellationToken.None);
            }
        }
    }
}
