using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §7.12 and DECISIONS W4-d T4.1 (4): rule health is a query over violations inside IRuleHealthStore; local
// demotions are one row per rule in rule_local_demotions, and a stored demotion is never raised (R-SEC-7).
public sealed class SqliteRuleHealthStoreTests : IAsyncLifetime
{
    private const int WindowDays = 30;
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteViolationStore violations = null!;
    private SqliteRuleHealthStore store = null!;
    private int line;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        violations = new SqliteViolationStore(database.Connections);
        store = new SqliteRuleHealthStore(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR17_Health_CountsWarnAndBlockViolationsInTheWindow_WithTheKindsApart()
    {
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open);
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Fixed);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Wrong);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.NotWanted);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.NotWanted);
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Suppressed);
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Bypassed);
        await AddAsync("no-db", RuleMode.Shadow, ViolationStatus.Wrong);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Wrong, Now.AddDays(-WindowDays).AddSeconds(-1));
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-WindowDays));

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 5, Token);

        Assert.Equal([new RuleHealth("no-db", 8, 1, 2, 1, 1, 5.0 / 8, WindowDays)], health.Value);
    }

    [Fact]
    public async Task FR17_Health_BelowTheMinimumSample_HasNoRate()
    {
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Wrong);
        await AddAsync("no-console", RuleMode.Warn, ViolationStatus.Open);
        await AddAsync("no-console", RuleMode.Block, ViolationStatus.Open);

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 2, Token);

        Assert.Equal(
            [new RuleHealth("no-console", 2, 0, 0, 0, 0, 0.0, WindowDays), new RuleHealth("no-db", 1, 1, 0, 0, 0, null, WindowDays)],
            health.Value);
    }

    // DECISIONS W4-f T4.10-2: one break can give a hook, a pre-commit and a check row; it is reported once.
    [Fact]
    public async Task FR17_Health_CountsOneBreakOnce_WhateverTheSources()
    {
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.Hook);
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.PreCommit);
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.Check);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open, contentHash: TestKeys.ContentHash, file: "src/b.ts");

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 1, Token);

        Assert.Equal([new RuleHealth("no-db", 2, 0, 0, 0, 0, 0.0, WindowDays)], health.Value);
    }

    // DECISIONS W4-f T4.10-2: a group is a false alarm when any of its rows is marked, with the kind of its newest marked
    // row; a later open row of the same break does not undo the mark.
    [Fact]
    public async Task FR17_Health_AGroupIsOneFalseAlarm_OfTheKindOfItsNewestMarkedRow()
    {
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Wrong, Now.AddDays(-3), TestKeys.ContentHash, ViolationSource.Hook);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.NotWanted, Now.AddDays(-2), TestKeys.ContentHash, ViolationSource.PreCommit);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-1), TestKeys.ContentHash, ViolationSource.Check);

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 1, Token);

        Assert.Equal([new RuleHealth("no-db", 1, 0, 1, 0, 0, 1.0, WindowDays)], health.Value);
    }

    // DECISIONS W4-f T4.10-3: after a demotion only violations after its time count, so a second step needs a fresh sample.
    [Fact]
    public async Task FR17_Health_AfterALocalDemotion_CountsOnlyLaterViolations()
    {
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Wrong, Now.AddDays(-5));
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Wrong, Now.AddDays(-4));
        await store.DemoteAsync(new RuleLocalDemotion("no-db", RuleMode.Warn, 1.0, 2, Now.AddDays(-4)), Token);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-3));
        await AddAsync("no-console", RuleMode.Warn, ViolationStatus.Wrong, Now.AddDays(-5));

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 1, Token);

        Assert.Equal(
            [new RuleHealth("no-console", 1, 1, 0, 0, 0, 1.0, WindowDays), new RuleHealth("no-db", 1, 0, 0, 0, 0, 0.0, WindowDays)],
            health.Value);
    }

    // The window starts windowDays before now, inclusive: a row one second earlier is not counted.
    [Fact]
    public async Task FR17_Health_ExcludesRowsBeforeTheWindow()
    {
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Wrong, Now.AddDays(-WindowDays).AddSeconds(-1));
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-WindowDays));

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 1, Token);

        Assert.Equal([new RuleHealth("no-db", 1, 0, 0, 0, 0, 0.0, WindowDays)], health.Value);
    }

    // Shadow violations are shown to nobody, so they are neither reported nor false alarms (SPEC.md §7.12).
    [Fact]
    public async Task FR17_Health_ShadowRowsAreNotReported()
    {
        await AddAsync("no-db", RuleMode.Shadow, ViolationStatus.Wrong);
        await AddAsync("no-db", RuleMode.Shadow, ViolationStatus.Open);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open);

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 1, Token);

        Assert.Equal([new RuleHealth("no-db", 1, 0, 0, 0, 0, 0.0, WindowDays)], health.Value);
    }

    // DECISIONS W4-f T4.10-3: only violations strictly after the demotion count; one recorded at its very time belongs
    // to the sample that caused it.
    [Fact]
    public async Task FR17_Health_ARowExactlyAtTheDemotionTime_IsNotCounted()
    {
        var at = Now.AddDays(-2);
        await AddAsync("no-db", RuleMode.Block, ViolationStatus.Wrong, at);
        await store.DemoteAsync(new RuleLocalDemotion("no-db", RuleMode.Warn, 1.0, 1, at), Token);
        await AddAsync("no-db", RuleMode.Warn, ViolationStatus.Open, at.AddTicks(1));

        var health = await store.ListHealthAsync(Now, WindowDays, minSample: 1, Token);

        Assert.Equal([new RuleHealth("no-db", 1, 0, 0, 0, 0, 0.0, WindowDays)], health.Value);
    }

    [Fact]
    public async Task FR17_Health_OfAnEmptyDatabase_IsEmpty() =>
        Assert.Empty((await store.ListHealthAsync(Now, WindowDays, minSample: 1, Token)).Value);

    [Fact]
    public async Task FR17_Demote_StoresALocalDemotion()
    {
        var demotion = new RuleLocalDemotion("no-db", RuleMode.Warn, 0.4, 20, Now);

        var stored = await store.DemoteAsync(demotion, Token);

        Assert.True(stored.Value);
        Assert.Equal([demotion], (await store.ListDemotionsAsync(Token)).Value);
    }

    [Fact]
    public async Task FR17_Demote_OneStepFurther_ReplacesTheDemotion()
    {
        await store.DemoteAsync(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.4, 20, Now), Token);
        var further = new RuleLocalDemotion("no-db", RuleMode.Shadow, 0.5, 30, Now.AddDays(1));

        var stored = await store.DemoteAsync(further, Token);

        Assert.True(stored.Value);
        Assert.Equal([further], (await store.ListDemotionsAsync(Token)).Value);
    }

    // R-SEC-7: Tenet may lower a mode, never raise one; a stored shadow demotion is not raised back to warn.
    [Fact]
    public async Task FR17_Demote_NeverRaisesAStoredDemotion()
    {
        var shadow = new RuleLocalDemotion("no-db", RuleMode.Shadow, 0.5, 30, Now);
        await store.DemoteAsync(shadow, Token);

        var stored = await store.DemoteAsync(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.4, 40, Now.AddDays(1)), Token);

        Assert.False(stored.Value);
        Assert.Equal([shadow], (await store.ListDemotionsAsync(Token)).Value);
    }

    [Fact]
    public async Task FR17_ClearDemotion_DeletesIt_AndIsFalseWhenNoneIsStored()
    {
        await store.DemoteAsync(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.4, 20, Now), Token);

        Assert.True((await store.ClearDemotionAsync("no-db", Token)).Value);
        Assert.False((await store.ClearDemotionAsync("no-db", Token)).Value);
        Assert.Empty((await store.ListDemotionsAsync(Token)).Value);
    }

    [Fact]
    public async Task Demote_ARuleIdThatIsNotASlug_IsKeyFormatInvalid()
    {
        var stored = await store.DemoteAsync(new RuleLocalDemotion("Not A Slug", RuleMode.Warn, 0.4, 20, Now), Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, stored.Error.Code);
        Assert.Equal(ErrorCode.KeyFormatInvalid, (await store.ClearDemotionAsync("Not A Slug", Token)).Error.Code);
    }

    [Theory]
    [InlineData(RuleMode.Block)]
    [InlineData(RuleMode.Off)]
    public async Task Demote_ToAModeThatIsNotWarnOrShadow_IsABug(RuleMode mode) =>
        await Assert.ThrowsAsync<ArgumentException>(() => store.DemoteAsync(new RuleLocalDemotion("no-db", mode, 0.4, 20, Now), Token));

    // Each call is its own break (its own content hash) unless a hash is given; a group is one (rule, file, hash).
    private async Task AddAsync(
        string ruleId,
        RuleMode mode,
        ViolationStatus status,
        DateTimeOffset? at = null,
        string? contentHash = null,
        ViolationSource source = ViolationSource.Check,
        string file = "src/a.ts")
    {
        line++;
        var start = status == ViolationStatus.Suppressed ? ViolationStatus.Suppressed : ViolationStatus.Open;
        var recorded = await violations.RecordAsync(
            [
                new NewViolation(
                    ruleId,
                    mode,
                    database.Redact("m"),
                    null,
                    source,
                    null,
                    database.Redact(file),
                    line,
                    contentHash ?? HashOf(line),
                    line,
                    at ?? Now.AddDays(-1),
                    start,
                    start == ViolationStatus.Suppressed ? database.Redact("ok") : null),
            ],
            Token);
        if (status is ViolationStatus.Open or ViolationStatus.Suppressed)
        {
            return;
        }

        var reason = status == ViolationStatus.Bypassed ? database.Redact("hotfix") : null;
        Assert.True((await violations.TransitionAsync([recorded.Value[0].Id], status, reason, Token)).Value);
    }

    private static string HashOf(int number) => number.ToString("x64", System.Globalization.CultureInfo.InvariantCulture);

    private static CancellationToken Token => StoreDatabase.Token;
}
