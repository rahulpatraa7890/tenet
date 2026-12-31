using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §7.9 and DECISIONS W4-f T5.2-1, T5.2-2: model profiles are a query over violations inside IModelProfileStore,
// not a SQL view. Breaks are distinct (model, rule, file, content_hash) groups of warn and block violations with a known
// model in the window; when any row of the (rule, file, content_hash) group of rule health (§7.12), of any model, is
// marked wrong, not_wanted, suppressed or bypassed, it is no break for any model (T5.2-13). Fixes are the groups whose
// newest row is fixed; last seen is the newest ts.
public sealed class SqliteModelProfileStoreTests : IAsyncLifetime
{
    private const int WindowDays = 30;
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteViolationStore violations = null!;
    private SqliteModelProfileStore store = null!;
    private int line;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        violations = new SqliteViolationStore(database.Connections);
        store = new SqliteModelProfileStore(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR13_Profiles_WithNoViolations_AreEmpty()
    {
        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Empty(profiles.Value);
    }

    [Fact]
    public async Task FR13_Profiles_CountWarnAndBlockBreaksPerModelAndRule_InTheWindow()
    {
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-3));
        await AddAsync("opus", "no-db", RuleMode.Block, ViolationStatus.Open, Now.AddDays(-2));
        await AddAsync("opus", "no-db", RuleMode.Shadow, ViolationStatus.Open, Now.AddDays(-1));
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-WindowDays).AddSeconds(-1));
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-WindowDays));
        await AddAsync("sonnet", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-4));

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Equal(
            [
                new ModelRuleProfile("opus", "no-db", 3, 0, Now.AddDays(-2)),
                new ModelRuleProfile("sonnet", "no-db", 1, 0, Now.AddDays(-4)),
            ],
            profiles.Value);
    }

    // SPEC.md §7.9 and FR-13: violations with an unknown model are left out of profiles.
    [Fact]
    public async Task FR13_Profiles_LeaveOutTheUnknownModel()
    {
        await AddAsync(ModelName.Unknown, "no-db", RuleMode.Block, ViolationStatus.Open);

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Empty(profiles.Value);
    }

    // DECISIONS W4-f T5.2-2: one break gives a hook, a pre-commit and a check row; it counts once per model.
    [Fact]
    public async Task FR13_Profiles_CountOneBreakOnce_WhateverTheSources_ButPerModel()
    {
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Block, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.PreCommit);
        await AddAsync("opus", "no-db", RuleMode.Block, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.Check);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, contentHash: TestKeys.ContentHash, file: "src/b.ts");
        await AddAsync("sonnet", "no-db", RuleMode.Warn, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.Check, session: TestKeys.Session1);

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Equal([2, 1], profiles.Value.Select(profile => profile.Breaks));
    }

    // SPEC.md §7.9: wrong, not_wanted, suppressed and bypassed violations are no breaks; with the grouping of §7.12 a
    // group with any such row is a false alarm, also when a later row of it is open.
    [Theory]
    [InlineData(ViolationStatus.Wrong)]
    [InlineData(ViolationStatus.NotWanted)]
    [InlineData(ViolationStatus.Suppressed)]
    [InlineData(ViolationStatus.Bypassed)]
    public async Task FR13_Profiles_DoNotCountAGroupWithAFalseAlarmRow(ViolationStatus marked)
    {
        await AddAsync("opus", "no-db", RuleMode.Warn, marked, Now.AddDays(-3), TestKeys.ContentHash, ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-1), TestKeys.ContentHash, ViolationSource.Check);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-5));

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Equal([new ModelRuleProfile("opus", "no-db", 1, 0, Now.AddDays(-5))], profiles.Value);
    }

    // Owner decision 2026-12-18 (DECISIONS T5.2-13): a false-alarm mark on any row of the (rule, file, content_hash)
    // group excludes the break from every model's profile, as in rule health (T4.10-2), also when the marked row is
    // attributed to the unknown model or to another model.
    [Theory]
    [InlineData(ModelName.Unknown)]
    [InlineData("sonnet")]
    public async Task FR13_Profiles_DoNotCountAGroup_WhenAnotherModelsRowOfItIsMarked(string markedModel)
    {
        await AddAsync(markedModel, "no-db", RuleMode.Warn, ViolationStatus.Wrong, Now.AddDays(-3), TestKeys.ContentHash, ViolationSource.Check);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-2), TestKeys.ContentHash, ViolationSource.Hook, session: TestKeys.Session1);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-5));

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Equal([new ModelRuleProfile("opus", "no-db", 1, 0, Now.AddDays(-5))], profiles.Value);
    }

    // DECISIONS T5.2-13: only a mark on a warn or block row of the same (rule, file, content_hash) group in the window
    // excludes a break; a mark in another file, before the window or on a shadow row does not.
    [Theory]
    [InlineData("src/b.ts", RuleMode.Warn, 3)]
    [InlineData("src/a.ts", RuleMode.Warn, WindowDays + 1)]
    [InlineData("src/a.ts", RuleMode.Shadow, 3)]
    public async Task FR13_Profiles_CountABreak_WhenTheMarkIsOutsideItsGroupWindowOrModes(
        string markedFile, RuleMode markedMode, int markedDaysAgo)
    {
        await AddAsync("opus", "no-db", markedMode, ViolationStatus.Wrong, Now.AddDays(-markedDaysAgo), TestKeys.ContentHash, ViolationSource.Check, markedFile);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-2), TestKeys.ContentHash, ViolationSource.Hook);

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Equal([new ModelRuleProfile("opus", "no-db", 1, 0, Now.AddDays(-2))], profiles.Value);
    }

    // DECISIONS W4-f T5.2-2: a fix is a group whose newest row is fixed; an older fixed row followed by an open one is not.
    [Fact]
    public async Task FR13_Profiles_CountAFix_WhenTheGroupsNewestRowIsFixed()
    {
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-3), TestKeys.ContentHash, ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Fixed, Now.AddDays(-2), TestKeys.ContentHash, ViolationSource.Check);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Fixed, Now.AddDays(-6), HashOf(900), ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, Now.AddDays(-5), HashOf(900), ViolationSource.Check);

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Equal([new ModelRuleProfile("opus", "no-db", 2, 1, Now.AddDays(-2))], profiles.Value);
    }

    // SPEC.md §7.9 (Details): models in ordinal order; within a model the rules in ordinal order of their ids.
    [Fact]
    public async Task FR13_Profiles_AreInOrdinalOrderOfModelThenRule()
    {
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open);
        await AddAsync("Opus", "no-db", RuleMode.Warn, ViolationStatus.Open);
        await AddAsync("opus", "a-rule", RuleMode.Warn, ViolationStatus.Open);
        await AddAsync("gpt-5", "no-db", RuleMode.Warn, ViolationStatus.Open);

        var profiles = await store.ListAsync(Now, WindowDays, Token);

        Assert.Equal(
            ["Opus/no-db", "gpt-5/no-db", "opus/a-rule", "opus/no-db"],
            profiles.Value.Select(profile => profile.Model + "/" + profile.RuleId));
    }

    // FR-26, SPEC.md §7.21 (T5.6-a5): the scorecard's breaks are the profile's, split by the UTC day each was last seen. A
    // break with rows before and after midnight counts once, on the day of its newest row.
    [Fact]
    public async Task FR26_BreaksByDay_AreTheHooksBreaks_OnTheDayAHookLastSawThem()
    {
        var midnight = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, midnight.AddTicks(-1), source: ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, midnight, source: ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, midnight.AddHours(-1), TestKeys.ContentHash, ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, midnight.AddHours(1), TestKeys.ContentHash, ViolationSource.Check);
        await AddAsync("Opus", "no-db", RuleMode.Block, ViolationStatus.Fixed, midnight, source: ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Wrong, midnight, source: ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Shadow, ViolationStatus.Open, midnight, source: ViolationSource.Hook);
        await AddAsync(ModelName.Unknown, "no-db", RuleMode.Warn, ViolationStatus.Open, midnight, source: ViolationSource.Hook);

        var byDay = await store.ListByDayAsync(Now, WindowDays, Token);

        Assert.Equal(
            [
                new ModelRuleBreaks("Opus", "no-db", "src/a.ts", new DateOnly(2026, 12, 10), 1),
                new ModelRuleBreaks("opus", "no-db", "src/a.ts", new DateOnly(2026, 12, 9), 2),
                new ModelRuleBreaks("opus", "no-db", "src/a.ts", new DateOnly(2026, 12, 10), 1),
            ],
            byDay.Value);
    }

    // T5.6-c1: the comparison needs each break's file, to tell whether its rule still covers it.
    [Fact]
    public async Task FR26_BreaksByDay_AreCountedPerFile_InOrdinalOrder()
    {
        var day = new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, day, source: ViolationSource.Hook, file: "src/b.ts");
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, day.AddDays(1), source: ViolationSource.Hook, file: "src/B.ts");
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, day, source: ViolationSource.Hook, file: "src/b.ts");

        Assert.Equal(
            [
                new ModelRuleBreaks("opus", "no-db", "src/B.ts", new DateOnly(2026, 12, 11), 1),
                new ModelRuleBreaks("opus", "no-db", "src/b.ts", new DateOnly(2026, 12, 10), 2),
            ],
            (await store.ListByDayAsync(Now, WindowDays, Token)).Value);
    }

    // T5.6-b1: only the scorecard leaves out what no hook recorded; the profile keeps counting every source.
    [Fact]
    public async Task FR26_BreaksNoHookRecorded_AreNotTheScorecards_ButStayInTheProfile()
    {
        foreach (var source in new[] { ViolationSource.PreCommit, ViolationSource.Ci, ViolationSource.Check })
        {
            await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, source: source);
        }

        Assert.Empty((await store.ListByDayAsync(Now, WindowDays, Token)).Value);
        Assert.Equal([3], (await store.ListAsync(Now, WindowDays, Token)).Value.Select(profile => profile.Breaks));
    }

    [Fact]
    public async Task FR26_AFalseAlarmMark_OnAnotherSourcesRow_RemovesTheHooksBreak()
    {
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Open, contentHash: TestKeys.ContentHash, source: ViolationSource.Hook);
        await AddAsync("opus", "no-db", RuleMode.Warn, ViolationStatus.Wrong, contentHash: TestKeys.ContentHash, source: ViolationSource.Check);

        Assert.Empty((await store.ListByDayAsync(Now, WindowDays, Token)).Value);
    }

    [Fact]
    public async Task FR26_BreaksByDay_RefuseAWindowBelowOneDay() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ListByDayAsync(Now, 0, Token));

    [Fact]
    public async Task FR13_Profiles_RefuseAWindowBelowOneDay() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ListAsync(Now, 0, Token));

    private async Task AddAsync(
        string model,
        string ruleId,
        RuleMode mode,
        ViolationStatus status,
        DateTimeOffset? at = null,
        string? contentHash = null,
        ViolationSource source = ViolationSource.Check,
        string file = "src/a.ts",
        string? session = null)
    {
        line++;
        var start = status == ViolationStatus.Suppressed ? ViolationStatus.Suppressed : ViolationStatus.Open;
        var recorded = await violations.RecordAsync(
            [
                new NewViolation(
                    ruleId,
                    mode,
                    database.Redact(model),
                    null,
                    source,
                    session,
                    database.Redact(file),
                    line,
                    contentHash ?? HashOf(line),
                    line,
                    at ?? Now.AddDays(-1),
                    start,
                    start == ViolationStatus.Suppressed ? database.Redact("ok") : null),
            ],
            Token);
        Assert.True(recorded.IsSuccess, recorded.IsSuccess ? null : recorded.Error.Message);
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
