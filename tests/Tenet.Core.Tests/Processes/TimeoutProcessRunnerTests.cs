using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

public sealed class TimeoutProcessRunnerTests
{
    private static readonly ProcessRequest Request = new("git", ["--version"], 1024);
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task InnerFinishesInTime_ResultIsPassedThrough()
    {
        var expected = Result<ProcessOutput>.Success(new ProcessOutput(0, "git version 2.0", ""));
        var inner = new FinishingRunner(expected);
        var runner = new TimeoutProcessRunner(inner, LongTimeout);

        var result = await runner.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Same(expected, result);
        Assert.Same(Request, inner.LastRequest);
    }

    [Fact]
    public async Task InnerFails_FailureIsPassedThrough()
    {
        var expected = Result<ProcessOutput>.Failure(new Error(ErrorCode.ProcessStartFailed, "git is not installed"));
        var runner = new TimeoutProcessRunner(new FinishingRunner(expected), LongTimeout);

        var result = await runner.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Same(expected, result);
    }

    [Fact]
    public async Task InnerRunsPastTheTimeout_IsATimeoutFailure()
    {
        var inner = new NeverFinishingRunner();
        var runner = new TimeoutProcessRunner(inner, ShortTimeout);

        var result = await runner.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
        Assert.Contains("git", result.Error.Message, StringComparison.Ordinal);
        Assert.True(inner.SawCancellation, "The inner runner must be told to stop (and kill the process) at the timeout.");
    }

    // R-CODE-11: the message does not change with the machine's language settings (German writes 100,5).
    [Fact]
    public async Task RCode11_TimeoutMessage_IsTheSameInEveryCulture()
    {
        var runner = new TimeoutProcessRunner(new NeverFinishingRunner(), TimeSpan.FromMilliseconds(100.5));
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var result = await runner.RunAsync(Request, TestContext.Current.CancellationToken);

            Assert.Equal("'git' did not finish within 100.5 ms.", result.Error.Message);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    // A caller's cancellation is not a timeout: it is passed on as cancellation, the normal .NET way (R-CODE-4).
    [Fact]
    public async Task CallerCancels_CancellationIsPassedOnNotReportedAsTimeout()
    {
        var inner = new NeverFinishingRunner();
        var runner = new TimeoutProcessRunner(inner, LongTimeout);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        caller.CancelAfter(ShortTimeout);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(Request, caller.Token));
        Assert.True(inner.SawCancellation);
    }

    // R-PERF-4: every external process has a timeout, so "no limit" is a bug in the wiring.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ZeroOrNegativeTimeout_IsRejected(int milliseconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TimeoutProcessRunner(new NeverFinishingRunner(), TimeSpan.FromMilliseconds(milliseconds)));
    }

    [Fact]
    public void InfiniteTimeout_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TimeoutProcessRunner(new NeverFinishingRunner(), Timeout.InfiniteTimeSpan));
    }

    // CancelAfter accepts at most uint.MaxValue - 1 ms (about 49.7 days); a larger limit is a wiring bug found at
    // construction, not on the first run.
    [Fact]
    public void TimeoutAboveTheTimerMaximum_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TimeoutProcessRunner(new NeverFinishingRunner(), TimeSpan.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TimeoutProcessRunner(new NeverFinishingRunner(), TimerMaximum + TimeSpan.FromMilliseconds(1)));
    }

    [Fact]
    public async Task TimeoutAtTheTimerMaximum_Works()
    {
        var expected = Result<ProcessOutput>.Success(new ProcessOutput(0, "", ""));
        var runner = new TimeoutProcessRunner(new FinishingRunner(expected), TimerMaximum);

        var result = await runner.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Same(expected, result);
    }

    private static TimeSpan TimerMaximum => TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private sealed class FinishingRunner(Result<ProcessOutput> result) : IProcessRunner
    {
        public ProcessRequest? LastRequest { get; private set; }

        public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(result);
        }
    }

    // Behaves like a real process that hangs: it only stops when its token is cancelled, and then throws.
    private sealed class NeverFinishingRunner : IProcessRunner
    {
        public bool SawCancellation { get; private set; }

        public async Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                SawCancellation = true;
                throw;
            }

            throw new InvalidOperationException("An infinite delay ended without cancellation.");
        }
    }
}
