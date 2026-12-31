using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Results;
using Tenet.Hooks.Tests.Checks;

namespace Tenet.Hooks.Tests;

/// <summary>
/// The one place that runs a step after a hook's check (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.6-2, T4.10-1, T4.6-i): a
/// step starts only when its minimum work time remains before the stop point, is stopped 50 ms before that point, and a
/// step marked so is skipped when the hook's result is a block; a skip, a failure or an overrun is logged once.
/// </summary>
public sealed class HookStepRunnerTests
{
    private static readonly HookRequest Request = new GitHookRequest(HookEvent.PreCommit, "/work");

    private readonly RecordingLogger logger = new();
    private int runs;
    private TimeSpan left = TimeSpan.FromSeconds(1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    public async Task FR17_AStep_StartsOnlyWithItsMinimumTimeLeft_AndASkipIsLoggedOnce(int leftMs, bool ran)
    {
        left = TimeSpan.FromMilliseconds(leftMs);

        await Runner().RunAsync(Step(200), Request, blocking: false, Token);

        Assert.Equal(ran ? 1 : 0, runs);
        Assert.Equal(ran ? 0 : 1, logger.Entries.Count);
    }

    [Fact]
    public async Task FR11_AStepFailure_IsLoggedOnce()
    {
        await Runner().RunAsync(Step(200, Result.Failure(new Error(ErrorCode.DatabaseBusy, "the database is busy"))), Request, blocking: false, Token);

        var entry = Assert.Single(logger.Entries);
        Assert.Contains("health failed: the database is busy", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR11_AStepThatRunsTooLong_IsStopped_AndLoggedOnce()
    {
        left = TimeSpan.FromMilliseconds(300);
        var slow = new HookFollowUp("health", TimeSpan.FromMilliseconds(200), async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Result.Success();
        });

        await Runner().RunAsync(slow, Request, blocking: false, Token);

        Assert.Contains("health was stopped", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    // Owner decision 2026-12-18 (DECISIONS T4.6-i): SQLite does not observe cancellation, so a step marked so does not
    // start when the hook's result is a block; the skip is logged and the block cannot be lost to an overrun.
    [Fact]
    public async Task FR11_WhenTheResultIsABlock_AStepMarkedSo_IsSkipped_AndLogged()
    {
        await Runner().RunAsync(Step(200) with { SkippedOnBlock = true }, Request, blocking: true, Token);

        Assert.Equal(0, runs);
        Assert.Contains("health was skipped: the hook's result is a block", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR11_WhenTheResultIsABlock_AStepNotMarked_StillRuns()
    {
        await Runner().RunAsync(Step(300), Request, blocking: true, Token);

        Assert.Equal(1, runs);
        Assert.Empty(logger.Entries);
    }

    private HookStepRunner Runner() => new(() => left, logger);

    private HookFollowUp Step(int minimumMs, Result? outcome = null) => new(
        "health",
        TimeSpan.FromMilliseconds(minimumMs),
        (_, _) =>
        {
            runs++;
            return Task.FromResult(outcome ?? Result.Success());
        });
}
