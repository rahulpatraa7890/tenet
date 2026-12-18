using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Results;
using Tenet.Hooks.Checks;

namespace Tenet.Hooks.Tests.Checks;

/// <summary>
/// Rule health as the last step of a hook call (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.6-2, T4.10-1, T4.6-h, T4.6-i): only
/// for the rules the run touched, from the modes their rule files set, through the hook's step runner (200 ms rule, not
/// when the result is a block); a skip or a failure is only logged, and each demotion applied is logged.
/// </summary>
public sealed class RuleHealthStepTests
{
    private static readonly Dictionary<string, RuleMode> Touched = new(StringComparer.Ordinal) { ["no-db"] = RuleMode.Block };

    private static readonly HookRequest Request = new GitHookRequest(HookEvent.PreCommit, "/work");

    private readonly FakeRuleHealth health = new();
    private readonly RecordingLogger logger = new();
    private TimeSpan left = TimeSpan.FromSeconds(1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR17_TheTouchedRules_AreEvaluated_FromTheirFileModes_AndADemotionIsLogged()
    {
        health.Demotions.Add(new RuleDemotionNotice("no-db", RuleMode.Warn, 3, 5));

        var demotions = await Step().RunAsync(Request, Touched, blocking: false, Token);

        Assert.Equal([new RuleDemotionNotice("no-db", RuleMode.Warn, 3, 5)], demotions);
        Assert.Equal(Touched, Assert.Single(health.Calls));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("tenet: rule no-db demoted locally to warn (false alarms 3/5); see tenet review", StringComparison.Ordinal));
    }

    // SPEC.md §3.3: health starts only when at least 200 ms remain before the stop point; a skip is logged once.
    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    public async Task FR17_Health_StartsOnlyWithAtLeast200MsLeft(int leftMs, bool evaluated)
    {
        left = TimeSpan.FromMilliseconds(leftMs);

        var demotions = await Step().RunAsync(Request, Touched, blocking: false, Token);

        Assert.Empty(demotions);
        Assert.Equal(evaluated, health.Calls.Count == 1);
        Assert.Equal(evaluated ? 0 : 1, logger.Entries.Count);
    }

    [Fact]
    public async Task FR17_NoTouchedRule_EvaluatesNothing()
    {
        var demotions = await Step().RunAsync(Request, new Dictionary<string, RuleMode>(StringComparer.Ordinal), blocking: false, Token);

        Assert.Empty(demotions);
        Assert.Empty(health.Calls);
        Assert.Empty(logger.Entries);
    }

    // The check's result stands whatever happens here; the failure is logged once.
    [Fact]
    public async Task FR17_AHealthFailure_IsOnlyLogged()
    {
        health.Error = new Error(ErrorCode.DatabaseBusy, "the database is busy");

        var demotions = await Step().RunAsync(Request, Touched, blocking: false, Token);

        Assert.Empty(demotions);
        Assert.Contains("the database is busy", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    // Owner decision 2026-12-18 (DECISIONS T4.6-i): with a block result health does not start, even with time left, so a
    // database that ignores cancellation cannot overrun the stop point; the skip is logged.
    [Fact]
    public async Task FR11_ABlockResult_SkipsHealth_AndLogsIt()
    {
        health.BlocksThread = true;

        var demotions = await Step().RunAsync(Request, Touched, blocking: true, Token);

        Assert.Empty(demotions);
        Assert.Empty(health.Calls);
        Assert.Contains("rule health was skipped: the hook's result is a block", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    // In post-tool-use health is a later step: it reads the touched rules when it runs, and is skipped on a block.
    [Fact]
    public async Task FR17_TheFollowUp_ReadsTheTouchedRulesWhenItRuns_AndIsSkippedOnABlock()
    {
        var touched = new TouchedRules();
        var followUp = Step().FollowUp(touched);
        touched.Record([FakeRuleFiles.Rule("no-db", RuleMode.Block)], ["no-db"]);

        var outcome = await followUp.Run(Request, Token);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(Touched, Assert.Single(health.Calls));
        Assert.True(followUp.SkippedOnBlock);
        Assert.Equal((RuleHealthStep.Name, RuleHealthStep.MinimumTimeLeft), (followUp.Name, followUp.MinimumTimeLeft));
    }

    private RuleHealthStep Step() => new(health, new HookStepRunner(() => left, logger), logger);
}

/// <summary>Rule health that records each evaluation and answers with <see cref="Demotions"/> or <see cref="Error"/>.</summary>
internal sealed class FakeRuleHealth : IRuleHealthService
{
    public List<IReadOnlyDictionary<string, RuleMode>> Calls { get; } = [];

    public List<RuleDemotionNotice> Demotions { get; } = [];

    public Error? Error { get; set; }

    /// <summary>Blocks its thread and ignores cancellation, as SQLite's busy wait and synchronous statements do.</summary>
    public bool BlocksThread { get; set; }

    public Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateAsync(
        IReadOnlyDictionary<string, RuleMode> fileModes, CancellationToken cancellationToken)
    {
        Calls.Add(fileModes);
        if (BlocksThread)
        {
            Thread.Sleep(TimeSpan.FromSeconds(5));
        }

        return Task.FromResult(Error is { } error
            ? Result<IReadOnlyList<RuleDemotionNotice>>.Failure(error)
            : Result<IReadOnlyList<RuleDemotionNotice>>.Success(Demotions));
    }

    public Task<Result<IReadOnlyList<RuleHealthReport>>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
}
