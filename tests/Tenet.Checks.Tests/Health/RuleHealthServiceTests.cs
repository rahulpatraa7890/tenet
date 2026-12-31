using Tenet.Checks.Health;
using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Checks.Tests.Health;

// SPEC.md §7.12 and DECISIONS W4-f T4.10: a rule whose false-alarm rate is above the limit is demoted one step locally,
// from its effective mode, never below shadow; only the rules a run touched are evaluated; nothing is ever raised.
public sealed class RuleHealthServiceTests
{
    private const int WindowDays = 30;
    private const int MinSample = 5;
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeHealthStore store = new();

    private RuleHealthService Service => new(store, new RulesConfig(RuleMode.Warn, WindowDays, MinSample, 0.3), new FixedClock(Now));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(RuleMode.Block, RuleMode.Warn)]
    [InlineData(RuleMode.Warn, RuleMode.Shadow)]
    public async Task FR17_ARateAboveTheLimit_DemotesOneStepLocally(RuleMode fileMode, RuleMode demotedTo)
    {
        store.Health.Add(Health("no-db", reported: 10, mismatch: 3, notWanted: 1));

        var notices = await Service.EvaluateAsync(Modes(("no-db", fileMode)), Token);

        Assert.Equal([new RuleDemotionNotice("no-db", demotedTo, 4, 10)], notices.Value);
        Assert.Equal([new RuleLocalDemotion("no-db", demotedTo, 0.4, 10, Now)], store.Demotions);
    }

    [Fact]
    public async Task FR17_ARateAtTheLimit_OrWithoutASample_DemotesNothing()
    {
        store.Health.Add(Health("at-limit", reported: 10, mismatch: 3));
        store.Health.Add(Health("too-few", reported: 4, mismatch: 4));

        var notices = await Service.EvaluateAsync(Modes(("at-limit", RuleMode.Block), ("too-few", RuleMode.Block)), Token);

        Assert.Empty(notices.Value);
        Assert.Empty(store.Demotions);
    }

    [Fact]
    public async Task FR17_OnlyTheRulesTheRunTouched_AreEvaluated()
    {
        store.Health.Add(Health("no-db", reported: 10, mismatch: 9));

        var notices = await Service.EvaluateAsync(Modes(("no-console", RuleMode.Block)), Token);

        Assert.Empty(notices.Value);
        Assert.Empty(store.Demotions);
    }

    // The next step starts from the effective mode: a rule already demoted to warn goes to shadow.
    [Fact]
    public async Task FR17_ADemotedRule_GoesOneStepFurtherFromItsEffectiveMode()
    {
        store.Demotions.Add(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, Now.AddDays(-3)));
        store.Health.Add(Health("no-db", reported: 6, notWanted: 3));

        var notices = await Service.EvaluateAsync(Modes(("no-db", RuleMode.Block)), Token);

        Assert.Equal([new RuleDemotionNotice("no-db", RuleMode.Shadow, 3, 6)], notices.Value);
        Assert.Equal([new RuleLocalDemotion("no-db", RuleMode.Shadow, 0.5, 6, Now)], store.Demotions);
    }

    // Never below shadow; an off rule is not run, so it is never demoted either.
    [Theory]
    [InlineData(RuleMode.Shadow)]
    [InlineData(RuleMode.Off)]
    public async Task FR17_AShadowOrOffRule_IsNeverDemoted(RuleMode fileMode)
    {
        store.Health.Add(Health("no-db", reported: 10, mismatch: 10));

        var notices = await Service.EvaluateAsync(Modes(("no-db", fileMode)), Token);

        Assert.Empty(notices.Value);
        Assert.Empty(store.Demotions);
    }

    // A rule file lowered below its stored demotion is the effective mode: a shadow file with a warn demotion stays put.
    [Fact]
    public async Task FR17_AFileModeBelowTheDemotion_IsTheEffectiveMode()
    {
        store.Demotions.Add(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, Now.AddDays(-3)));
        store.Health.Add(Health("no-db", reported: 10, mismatch: 10));

        var notices = await Service.EvaluateAsync(Modes(("no-db", RuleMode.Shadow)), Token);

        Assert.Empty(notices.Value);
        Assert.Equal(RuleMode.Warn, Assert.Single(store.Demotions).DemotedTo);
    }

    [Fact]
    public async Task FR17_NoTouchedRule_ReadsNothing()
    {
        store.Fail = new Error(ErrorCode.DatabaseBusy, "locked");

        Assert.Empty((await Service.EvaluateAsync(Modes(), Token)).Value);
    }

    [Fact]
    public async Task FR17_AStoreFailure_IsTheResult()
    {
        store.Fail = new Error(ErrorCode.DatabaseBusy, "locked");

        Assert.Equal(ErrorCode.DatabaseBusy, (await Service.EvaluateAsync(Modes(("no-db", RuleMode.Block)), Token)).Error.Code);
        Assert.Equal(ErrorCode.DatabaseBusy, (await Service.ListAsync(Token)).Error.Code);
    }

    [Fact]
    public async Task FR17_TheList_HoldsDemotedAndPoorHealthRules_InIdOrder()
    {
        var demotion = new RuleLocalDemotion("b-demoted", RuleMode.Shadow, 0.5, 10, Now.AddDays(-3));
        store.Demotions.Add(demotion);
        var poor = Health("a-poor", reported: 10, mismatch: 4);
        store.Health.Add(poor);
        store.Health.Add(Health("c-healthy", reported: 10, mismatch: 1));
        store.Health.Add(Health("d-small", reported: 2, mismatch: 2));

        var listed = await Service.ListAsync(Token);

        Assert.Equal(
            [new RuleHealthReport("a-poor", poor, null, true), new RuleHealthReport("b-demoted", null, demotion, false)],
            listed.Value);
        Assert.Equal((Now, WindowDays, MinSample), store.LastQuery);
    }

    private static IReadOnlyDictionary<string, RuleMode> Modes(params (string Id, RuleMode Mode)[] modes) =>
        modes.ToDictionary(entry => entry.Id, entry => entry.Mode, StringComparer.Ordinal);

    private static RuleHealth Health(string ruleId, int reported, int mismatch = 0, int notWanted = 0)
    {
        var falseAlarms = mismatch + notWanted;
        return new RuleHealth(ruleId, reported, mismatch, notWanted, 0, 0, reported >= MinSample ? (double)falseAlarms / reported : null, WindowDays);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    // Keeps a demotion and refuses a raise, as SqliteRuleHealthStore does.
    private sealed class FakeHealthStore : IRuleHealthStore
    {
        public List<RuleHealth> Health { get; } = [];

        public List<RuleLocalDemotion> Demotions { get; } = [];

        public Error? Fail { get; set; }

        public (DateTimeOffset Now, int WindowDays, int MinSample)? LastQuery { get; private set; }

        public Task<Result<IReadOnlyList<RuleHealth>>> ListHealthAsync(
            DateTimeOffset now, int windowDays, int minSample, CancellationToken cancellationToken)
        {
            LastQuery = (now, windowDays, minSample);
            return Task.FromResult(Fail is { } error
                ? Result<IReadOnlyList<RuleHealth>>.Failure(error)
                : Result<IReadOnlyList<RuleHealth>>.Success([.. Health.OrderBy(health => health.RuleId, StringComparer.Ordinal)]));
        }

        public Task<Result<IReadOnlyList<RuleLocalDemotion>>> ListDemotionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Fail is { } error
                ? Result<IReadOnlyList<RuleLocalDemotion>>.Failure(error)
                : Result<IReadOnlyList<RuleLocalDemotion>>.Success([.. Demotions.OrderBy(demotion => demotion.RuleId, StringComparer.Ordinal)]));

        public Task<Result<bool>> DemoteAsync(RuleLocalDemotion demotion, CancellationToken cancellationToken)
        {
            if (Fail is { } error)
            {
                return Task.FromResult(Result<bool>.Failure(error));
            }

            var existing = Demotions.FindIndex(stored => stored.RuleId == demotion.RuleId);
            if (existing >= 0 && Demotions[existing].DemotedTo < demotion.DemotedTo)
            {
                return Task.FromResult(Result<bool>.Success(false));
            }

            if (existing >= 0)
            {
                Demotions.RemoveAt(existing);
            }

            Demotions.Add(demotion);
            return Task.FromResult(Result<bool>.Success(true));
        }

        public Task<Result<bool>> ClearDemotionAsync(string ruleId, CancellationToken cancellationToken) =>
            Task.FromResult(Result<bool>.Success(Demotions.RemoveAll(demotion => demotion.RuleId == ruleId) > 0));
    }
}
