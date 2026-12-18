using System.Diagnostics;
using System.Text;

namespace Tenet.Cli.Tests;

/// <summary>
/// The slim composition root of <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> (R-PAT-11, R-PERF-1): it picks the tool's adapter,
/// keeps Tenet's own budget counted from program start, and fails open on anything it cannot use (SPEC.md §3.3, §4.2).
/// These calls run outside any repository, so the events capture nothing; capture is tested in Capture/HookCaptureTests.
/// </summary>
/// <remarks>
/// The class runs in the <see cref="HookProcessCollection"/>, alone, because its stuck-stdin test times the real program
/// against the 2 s budget; that test also carries the HookProcess category, which CI runs in its own step against the
/// native AOT build (<see cref="HookProcessExecutable"/>). The class's other process tests run the JIT build next to the tests.
/// </remarks>
[Collection(HookProcessCollection.Name)]
public sealed class HookCompositionRootTests
{
    private const int TestTimeoutMs = 15_000;
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BehaviourWorkBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BehaviourWatchdogLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SpecBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TimerMargin = TimeSpan.FromMilliseconds(500);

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
    public void ClaudeCodeEvent_WithARealPayload_ExitsZero_WithNoOutput(string hookEvent, string fixture)
    {
        var result = Run(["hook", "claude-code", hookEvent], ClaudeCodeHookFixtures.Read(fixture));

        Assert.Equal((0, "", ""), result);
    }

    [Theory]
    [InlineData("pre-commit")]
    [InlineData("post-commit")]
    public void GitEvent_ExitsZero_WithNoOutput(string hookEvent)
    {
        var result = Run(["hook", "git", hookEvent], []);

        Assert.Equal((0, "", ""), result);
    }

    // SPEC.md §4.2: a Claude Code hook fails open with exit 1 (non-blocking) and a one-line warning on stderr.
    [Theory]
    [InlineData("hook claude-code stop", "not json")]
    [InlineData("hook claude-code no-such-event", "{}")]
    [InlineData("hook claude-code", "{}")]
    [InlineData("hook claude-code stop extra", "{}")]
    public void ClaudeCode_UnusableCall_FailsOpen(string commandLine, string payload)
    {
        var (exitCode, stdout, stderr) = Run(commandLine.Split(' '), Encoding.UTF8.GetBytes(payload));

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        AssertOneLineWarning(stderr);
    }

    // SPEC.md §4.2: an unknown tool word exits 0 with a clear one-line message, never the usage exit 2, because exit 2
    // would block or deny in an AI tool (for example a tool configured by a newer tenet init).
    [Theory]
    [InlineData("hook cursor after-edit")]
    [InlineData("hook SECRET-MARKER stop")]
    [InlineData("hook  stop")]
    public void UnknownTool_ExitsZero_WithAClearOneLineMessage(string commandLine)
    {
        var (exitCode, stdout, stderr) = Run(commandLine.Split(' '), []);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stdout);
        AssertOneLineWarning(stderr);
        Assert.Contains("no hooks for that tool", stderr, StringComparison.Ordinal);
        Assert.Contains("usage: tenet hook <claude-code|git> <event>", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-MARKER", stderr, StringComparison.Ordinal);
    }

    // SPEC.md §4.2: an empty call exits 0 with a clear one-line message.
    [Fact]
    public void EmptyCall_ExitsZero_WithTheUsageOnStderr()
    {
        var (exitCode, stdout, stderr) = Run(["hook"], []);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stdout);
        Assert.Equal("tenet: usage: tenet hook <claude-code|git> <event>\n", stderr);
    }

    // SPEC.md §4.2: --help exits 0 with a clear one-line message; it is asked for, so it is command output (stdout).
    [Theory]
    [InlineData("hook --help")]
    [InlineData("hook -h")]
    [InlineData("hook -?")]
    [InlineData("hook claude-code --help")]
    [InlineData("hook git post-commit --help")]
    public void Help_ExitsZero_WithTheUsageOnStdout(string commandLine)
    {
        var (exitCode, stdout, stderr) = Run(commandLine.Split(' '), []);

        Assert.Equal(0, exitCode);
        Assert.Equal("tenet: usage: tenet hook <claude-code|git> <event>\n", stdout);
        Assert.Equal("", stderr);
    }

    // Owner decision (SPEC.md §3.3): the clock starts at the first statement of the program, and the work stops about
    // 200 ms before the 2 s budget ends, so Tenet writes its output and exits on its own.
    [Theory]
    [InlineData(0, 1_800)]
    [InlineData(50, 1_750)]
    [InlineData(1_799, 1)]
    [InlineData(1_800, 1)]
    [InlineData(5_000, 1)]
    public void WorkBudget_IsWhatIsLeftOf1800MsAfterProgramStart(int elapsedMs, int expectedMs)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), HookCompositionRoot.WorkBudget(TimeSpan.FromMilliseconds(elapsedMs)));
    }

    // SPEC.md §3.3, §5.2: checks.timeout_ms is the hook budget and may only lower it; the work stops 200 ms before its end.
    // Zero: no time is left, so the work does not start at all (T1.13 review N3: no race with the clock).
    [Theory]
    [InlineData(2_000, 0, 1_800)]
    [InlineData(2_000, 50, 1_750)]
    [InlineData(1_000, 0, 800)]
    [InlineData(1_000, 300, 500)]
    [InlineData(100, 0, 0)]
    [InlineData(1_000, 5_000, 0)]
    public void ConfiguredWorkBudget_IsTimeoutMsLess200MsLessTheTimeSinceProgramStart(int timeoutMs, int elapsedMs, int expectedMs)
    {
        Assert.Equal(
            TimeSpan.FromMilliseconds(expectedMs),
            HookCompositionRoot.ConfiguredWorkBudget(timeoutMs, TimeSpan.FromMilliseconds(elapsedMs)));
    }

    // SPEC.md §3.3: the time a later step of a hook (the handoff) still has, counted to the point where Tenet stops its
    // work: the work stop from program start, or checks.timeout_ms less 200 ms when that is lower; never negative.
    [Theory]
    [InlineData(1_800, 2_000, 0, 1_800)]
    [InlineData(1_800, 2_000, 1_600, 200)]
    [InlineData(1_800, 500, 0, 300)]
    [InlineData(1_800, 500, 350, 0)]
    [InlineData(1_800, 1_000, 5_000, 0)]
    [InlineData(10_000, 2_000, 100, 9_900)]
    [InlineData(10_000, 1_000, 100, 700)]
    public void FR14_WorkTimeLeft_CountsToTheStopPoint(int workStopMs, int timeoutMs, int elapsedMs, int expectedMs)
    {
        Assert.Equal(
            TimeSpan.FromMilliseconds(expectedMs),
            HookCompositionRoot.WorkTimeLeft(TimeSpan.FromMilliseconds(workStopMs), timeoutMs, TimeSpan.FromMilliseconds(elapsedMs)));
    }

    [Theory]
    [InlineData(0, 1_900)]
    [InlineData(50, 1_850)]
    [InlineData(5_000, 1)]
    public void WatchdogLimit_IsWhatIsLeftOf1900MsAfterProgramStart(int elapsedMs, int expectedMs)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), HookCompositionRoot.WatchdogLimit(TimeSpan.FromMilliseconds(elapsedMs)));
    }

    // The budget counts from program start, not from when the hook branch begins: a program that started long ago has
    // no time left, so even a hook whose stdin never ends returns at once.
    [Fact(Timeout = TestTimeoutMs)]
    public async Task Run_ProgramStartedLongAgo_ReturnsAtOnce()
    {
        var fiveSecondsAgo = Stopwatch.GetTimestamp() - (5 * Stopwatch.Frequency);
        using var stdin = new NeverEndingStream();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var clock = Stopwatch.StartNew();

        var exitCode = await Task.Run(
            () => HookCompositionRoot.Run(["hook", "claude-code", "stop"], fiveSecondsAgo, () => stdin, stdout, stderr, Path.GetTempPath),
            Token);

        Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(500), $"Run took {clock.Elapsed.TotalMilliseconds:0} ms.");
        Assert.True(exitCode is 0 or 1, $"exit {exitCode} could block the tool.");
    }

    [Fact]
    public void Guard_HookFinishes_ItsExitCodeIsReturned()
    {
        Assert.Equal(1, HookCompositionRoot.Guard(() => Task.FromResult(1), TimeSpan.FromSeconds(10)));
    }

    // R-CODE-6: the last-resort catch. Whatever escapes the hook (even the stdin or console failing) exits 0.
    [Fact]
    public void Guard_HookThrows_ExitsZero()
    {
        Assert.Equal(0, HookCompositionRoot.Guard(() => throw new InvalidOperationException(), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Guard_HookFaults_ExitsZero()
    {
        Assert.Equal(0, HookCompositionRoot.Guard(FaultAsync, TimeSpan.FromSeconds(10)));

        static async Task<int> FaultAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException();
        }
    }

    // The watchdog is a blocking wait on the calling (main) thread, so it ends the hook even when nothing else runs.
    [Fact(Timeout = TestTimeoutMs)]
    public async Task Guard_HookNeverFinishes_ExitsZero_AtTheLimit()
    {
        var never = new TaskCompletionSource<int>();

        var exitCode = await Task.Run(() => HookCompositionRoot.Guard(() => never.Task, TimeSpan.FromMilliseconds(100)), Token);

        Assert.Equal(0, exitCode);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Guard_HookBlocksItsThread_ExitsZero_AtTheLimit()
    {
        using var release = new ManualResetEventSlim();
        try
        {
            var exitCode = await Task.Run(
                () => HookCompositionRoot.Guard(
                    () =>
                    {
                        release.Wait(TimeSpan.FromSeconds(30));
                        return Task.FromResult(1);
                    },
                    TimeSpan.FromMilliseconds(100)),
                Token);

            Assert.Equal(0, exitCode);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void Run_StdinCannotBeOpened_ExitsZero()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = HookCompositionRoot.Run(
            ["hook", "claude-code", "stop"],
            Stopwatch.GetTimestamp(),
            () => throw new IOException("no stdin"),
            stdout,
            stderr,
            Path.GetTempPath);

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void Run_ConsoleFailsWithAnUnexpectedError_ExitsZero()
    {
        using var stdin = new MemoryStream(Encoding.UTF8.GetBytes("not json"));
        using var broken = new BrokenWriter();

        var exitCode = HookCompositionRoot.Run(
            ["hook", "claude-code", "stop"],
            Stopwatch.GetTimestamp(),
            () => stdin,
            broken,
            broken,
            Path.GetTempPath);

        Assert.Equal(0, exitCode);
    }

    // The real executable: Program sends `hook` to the slim root, and the hook's exit code reaches the calling tool.
    // A JIT build on a loaded machine may reach the main-thread watchdog (1.9 s) before the work writes its output; that
    // exits 0, which is also a correct fail-open outcome (SPEC.md §3.3, §4.2). So this asserts only what
    // the SPEC guarantees: the adapter's own outcome, or the watchdog's, and never a blocking exit 2.
    [Theory]
    [InlineData("hook claude-code stop", "not json", 1)]
    [InlineData("hook git post-commit", "", 0)]
    public async Task TenetExecutable_HookCall_ExitsWithTheAdaptersCode_OrFailsOpenSilently(string commandLine, string payload, int adapterExitCode)
    {
        using var process = StartTenet(TenetExecutable(), commandLine.Split(' '));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(ProcessTimeout);
        await process.StandardInput.WriteAsync(payload.AsMemory(), timeout.Token);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);

        Assert.Equal("", await output);
        AssertFailOpenOutcome(process.ExitCode, await error, adapterExitCode);
        if (process.ExitCode == 1)
        {
            AssertOneLineWarning(await error);
        }
    }

    // SPEC.md §3.3: the AI tool never closes stdin; Tenet still stops on its own and fails open. With exit 1 the work's
    // budget (1.8 s) ran out and its warning was written; on a loaded machine the main-thread watchdog (1.9 s) may end the
    // program first, with exit 0 (its warning may or may not be written yet). Both are correct fail-open outcomes; exit 2 never is.
    // This runs the native AOT build, like the other HookProcess tests (owner decision 2026-12-11, G1-e), and is skipped
    // without one. Its start-up and exit still fall outside the program's own clock and vary with the machine (for the
    // JIT build, a fresh build's first start took 3.5 s here). So the stuck call is compared
    // with a quick hook call started just before and just after it, which pays the same start-up and exit: the stuck call
    // may take at most the 2 s budget of SPEC.md §3.3, plus a margin for timers on a loaded machine, longer than the
    // faster of them. A first, unmeasured quick call absorbs the cost of the first start. The strict under-2 s wall-time
    // check belongs to the AOT timing test of T4.12 (R-PERF-1).
    [Fact(Timeout = TestTimeoutMs)]
    [Trait("Category", HookProcessCollection.Category)]
    public async Task TenetExecutable_StdinNeverCloses_StopsOnItsOwn_FailingOpen()
    {
        var executable = HookProcessExecutable.FullPath();
        await TimeQuickHookCallAsync(executable);
        var quickBefore = await TimeQuickHookCallAsync(executable);

        var clock = Stopwatch.StartNew();
        using var process = StartTenet(executable, ["hook", "claude-code", "stop"]);
        await process.StandardInput.WriteAsync("{\"session_id\":".AsMemory(), Token);
        await process.StandardInput.FlushAsync(Token);
        var error = process.StandardError.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        clock.Stop();
        process.StandardInput.Close();

        var quickAfter = await TimeQuickHookCallAsync(executable);

        AssertFailOpenOutcome(process.ExitCode, await error, adapterExitCode: 1);
        if (process.ExitCode == 1)
        {
            Assert.Contains("did not finish within", await error, StringComparison.Ordinal);
        }

        var quick = quickBefore < quickAfter ? quickBefore : quickAfter;
        var allowed = SpecBudget + TimerMargin;
        Assert.True(
            clock.Elapsed - quick < allowed,
            $"tenet hook took {clock.Elapsed.TotalMilliseconds:0} ms; a quick hook call took {quick.TotalMilliseconds:0} ms.");
    }

    /// <summary>
    /// The exit is the adapter's own code or the watchdog's exit 0, never exit 2, which blocks. The watchdog can fire just
    /// after the work wrote its warning and before the main thread saw it finish, so exit 0 may come with that one-line
    /// warning or with nothing; both are correct fail-open outcomes (SPEC.md §3.3, §4.2).
    /// </summary>
    private static void AssertFailOpenOutcome(int exitCode, string stderr, int adapterExitCode)
    {
        Assert.NotEqual(2, exitCode);
        Assert.True(
            exitCode == adapterExitCode || exitCode == 0,
            $"exit {exitCode} is neither the adapter's {adapterExitCode} nor the watchdog's 0 (stderr: '{stderr.Trim()}').");
        if (stderr.Length > 0)
        {
            AssertOneLineWarning(stderr);
        }
    }

    private static void AssertOneLineWarning(string stderr)
    {
        Assert.StartsWith("tenet: ", stderr, StringComparison.Ordinal);
        Assert.EndsWith("\n", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', stderr.TrimEnd('\n', '\r'));
    }

    private static (int ExitCode, string Stdout, string Stderr) Run(string[] args, byte[] payload)
    {
        using var stdin = new MemoryStream(payload);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        // Behaviour tests use their own limits: the largest work budget and a generous watchdog, so a loaded test machine
        // (thread-pool delays) cannot turn their exact outcome into the watchdog's exit 0. Timing is tested separately.
        var exitCode = HookCompositionRoot.Run(args, BehaviourWorkBudget, BehaviourWatchdogLimit, () => stdin, stdout, stderr, Path.GetTempPath);

        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    // A hook call that ends at once (git post-commit, stdin closed): the same start-up and exit as the stuck call, with
    // almost no work in between.
    private static async Task<TimeSpan> TimeQuickHookCallAsync(string executable)
    {
        var clock = Stopwatch.StartNew();
        using var process = StartTenet(executable, ["hook", "git", "post-commit"]);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(Token);
        var error = process.StandardError.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        clock.Stop();

        Assert.Equal("", await output);
        AssertFailOpenOutcome(process.ExitCode, await error, adapterExitCode: 0);
        return clock.Elapsed;
    }

    private static Process StartTenet(string executable, IEnumerable<string> args)
    {
        var startInfo = new ProcessStartInfo(executable)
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

        return Process.Start(startInfo) ?? throw new InvalidOperationException("tenet did not start.");
    }

    private static string TenetExecutable()
    {
        var name = OperatingSystem.IsWindows() ? "tenet.exe" : "tenet";
        var path = Path.Combine(AppContext.BaseDirectory, name);
        Assert.True(File.Exists(path), $"{name} not found next to the tests in {AppContext.BaseDirectory}.");
        return path;
    }

    /// <summary>stdin that the AI tool never closes; its reads never complete.</summary>
    private sealed class NeverEndingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            new TaskCompletionSource<int>().Task;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(new TaskCompletionSource<int>().Task);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A console writer that fails with an error the hook does not expect.</summary>
    private sealed class BrokenWriter : StringWriter
    {
        public override void Write(string? value) => throw new InvalidOperationException("console broken");

        public override Task WriteAsync(string? value) => throw new InvalidOperationException("console broken");

        public override Task FlushAsync() => throw new InvalidOperationException("console broken");
    }
}
