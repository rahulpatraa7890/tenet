using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Results;
using Tenet.Hooks.Tests.Checks;

namespace Tenet.Hooks.Tests;

/// <summary>
/// The steps of one post-tool-use call (SPEC.md §3.3; DECISIONS W4-f T4.6-2, T4.10-1): the check first, then each later
/// step (capture, then the handoff, then rule health) only when its minimum work time remains; a later step's failure or
/// skip is only logged, and the check's result is the call's result.
/// </summary>
public sealed class PostToolUseWorkTests
{
    private static readonly HookRequest Request =
        new AgentHookRequest(HookEvent.PostToolUse, "/work", AiTool.ClaudeCode, "s-1", null, null, null);

    private static readonly HookResponse Broken = HookResponse.Violations("tenet: 1 rule broken\n", hasBlockModeViolation: false);

    private readonly List<string> order = [];
    private readonly RecordingLogger logger = new();
    private TimeSpan left = TimeSpan.FromSeconds(1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR10_TheCheckRunsFirst_ThenEachLaterStepInOrder()
    {
        var work = Work(Check(Broken), Step("capture", 300), Step("handoff", 300), Step("health", 200));

        var result = await work.RunAsync(Request, Token);

        Assert.Same(Broken, result.Value);
        Assert.Equal(["check", "capture", "handoff", "health"], order);
    }

    // SPEC.md §3.3: a later step starts only when at least its minimum remains before the stop point; a skip is logged.
    [Theory]
    [InlineData(299, new[] { "check", "health" })]
    [InlineData(300, new[] { "check", "capture", "health" })]
    [InlineData(199, new[] { "check" })]
    public async Task FR10_ALaterStep_StartsOnlyWithItsMinimumTimeLeft(int leftMs, string[] expected)
    {
        left = TimeSpan.FromMilliseconds(leftMs);

        var result = await Work(Check(Broken), Step("capture", 300), Step("health", 200)).RunAsync(Request, Token);

        Assert.Same(Broken, result.Value);
        Assert.Equal(expected, order);
        Assert.Equal(expected.Length < 3, logger.Entries.Count > 0);
    }

    // DECISIONS W4-f T4.6-2: exit 2 with the violation message wins over any later failure.
    [Fact]
    public async Task FR11_ALaterStepFailure_IsLogged_AndTheViolationsStay()
    {
        var work = Work(Check(Broken), Step("capture", 300, Result.Failure(new Error(ErrorCode.DatabaseBusy, "busy"))), Step("handoff", 300));

        var result = await work.RunAsync(Request, Token);

        Assert.Same(Broken, result.Value);
        Assert.Equal(["check", "capture", "handoff"], order);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("capture", StringComparison.Ordinal));
    }

    // A later step that runs past the stop point is stopped, so the check's result still goes out.
    [Fact]
    public async Task FR11_ALaterStepThatRunsTooLong_IsStopped_AndTheViolationsStay()
    {
        left = TimeSpan.FromMilliseconds(400);
        var slow = new HookFollowUp("capture", TimeSpan.FromMilliseconds(300), async (_, cancellationToken) =>
        {
            order.Add("capture");
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Result.Success();
        });

        var result = await Work(Check(Broken), slow).RunAsync(Request, Token);

        Assert.Same(Broken, result.Value);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("capture", StringComparison.Ordinal));
    }

    // A failed check still lets capture run (the session is still recorded); the check's failure then fails the hook open.
    [Fact]
    public async Task FR01_AFailedCheck_StillCaptures_AndIsTheResult()
    {
        var failed = Result<HookResponse>.Failure(new Error(ErrorCode.CheckEngineFailed, "ast-grep failed"));

        var result = await Work((_, _) => { order.Add("check"); return Task.FromResult(failed); }, Step("capture", 300)).RunAsync(Request, Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Equal(["check", "capture"], order);
    }

    // Owner decisions 2026-12-18 and 2026-12-24 (DECISIONS T4.6-i, T4.6-j): SQLite does not observe cancellation (busy wait,
    // synchronous statements), so with a block result neither capture nor rule health starts at all; each skip is logged and
    // exit 2 stays. The steps here block their thread and ignore their token, as SQLite would.
    [Fact]
    public async Task FR11_ABlockResult_SkipsCaptureAndRuleHealth_AndLogsIt()
    {
        var blocked = HookResponse.Violations("tenet: 1 rule broken\n", hasBlockModeViolation: true);
        HookFollowUp Slow(string name, int minimumMs) => new(name, TimeSpan.FromMilliseconds(minimumMs), (_, _) =>
        {
            order.Add(name);
            Thread.Sleep(TimeSpan.FromSeconds(5));
            return Task.FromResult(Result.Success());
        })
        { SkippedOnBlock = true };

        var result = await Work(Check(blocked), Slow("capture", 300), Slow("rule health", 200)).RunAsync(Request, Token);

        Assert.Same(blocked, result.Value);
        Assert.Equal(["check"], order);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("capture was skipped: the hook's result is a block", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("rule health was skipped: the hook's result is a block", StringComparison.Ordinal));
    }

    // A warn result is not a block: rule health still runs.
    [Fact]
    public async Task FR17_AWarnResult_StillRunsRuleHealth()
    {
        var health = Step("rule health", 200) with { SkippedOnBlock = true };

        await Work(Check(Broken), health).RunAsync(Request, Token);

        Assert.Equal(["check", "rule health"], order);
    }

    private PostToolUseWork Work(HookWork check, params HookFollowUp[] steps) => new(check, steps, new HookStepRunner(() => left, logger));

    private HookWork Check(HookResponse response) => (_, _) =>
    {
        order.Add("check");
        return Task.FromResult(Result<HookResponse>.Success(response));
    };

    private HookFollowUp Step(string name, int minimumMs, Result? outcome = null) => new(
        name,
        TimeSpan.FromMilliseconds(minimumMs),
        (_, _) =>
        {
            order.Add(name);
            return Task.FromResult(outcome ?? Result.Success());
        });
}
