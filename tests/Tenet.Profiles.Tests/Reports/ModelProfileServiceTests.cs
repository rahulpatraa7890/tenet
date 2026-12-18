using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Profiles.Reports;

namespace Tenet.Profiles.Tests.Reports;

// FR-13, SPEC.md §7.9 (Details; DECISIONS W4-f T5.2-3, T5.2-4, T5.2-7 … T5.2-9): the profile of `tenet profiles` is the
// store's rows over the window `rules.health_window_days` up to now, one block per model in the store's order (ordinal
// model, then ordinal rule id), optionally only the model named exactly; no database yet is no data.
public sealed class ModelProfileServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR13_TheReport_AsksTheStoreForTheWindowUpToNow_AndCarriesTheWindow()
    {
        var store = new FakeProfiles();

        var report = await new ModelProfileService(store, new FixedClock(Now), 14).ReportAsync(null, Token);

        Assert.Equal((Now, 14), store.Asked.Single());
        Assert.Equal(14, report.Value.WindowDays);
        Assert.Empty(report.Value.Models);
    }

    [Fact]
    public async Task FR13_Rows_AreGroupedIntoOneBlockPerModel_InTheStoresOrder()
    {
        var store = new FakeProfiles(Row("Opus", "a-rule"), Row("Opus", "b-rule"), Row("opus", "a-rule"), Row("sonnet", "c-rule"));

        var report = await new ModelProfileService(store, new FixedClock(Now), 30).ReportAsync(null, Token);

        Assert.Equal(["Opus", "opus", "sonnet"], report.Value.Models.Select(model => model.Model));
        Assert.Equal(["a-rule", "b-rule"], report.Value.Models[0].Rules.Select(rule => rule.RuleId));
        Assert.Equal(["a-rule"], report.Value.Models[1].Rules.Select(rule => rule.RuleId));
    }

    // `--model` is an exact, ordinal match (T5.2-4): another letter case is another model.
    [Fact]
    public async Task FR13_AModelFilter_KeepsOnlyThatModel_MatchedExactly()
    {
        var store = new FakeProfiles(Row("Opus", "a-rule"), Row("opus", "b-rule"), Row("opus-4", "c-rule"));

        var report = await new ModelProfileService(store, new FixedClock(Now), 30).ReportAsync("opus", Token);

        var only = Assert.Single(report.Value.Models);
        Assert.Equal(("opus", "b-rule"), (only.Model, Assert.Single(only.Rules).RuleId));
    }

    [Fact]
    public async Task FR13_AModelWithNoData_GivesNoBlock()
    {
        var store = new FakeProfiles(Row("opus", "a-rule"));

        var report = await new ModelProfileService(store, new FixedClock(Now), 30).ReportAsync("sonnet", Token);

        Assert.Empty(report.Value.Models);
    }

    // No database yet is no data (T5.2-4): the database is not created, so there is no store to ask.
    [Fact]
    public async Task FR13_NoDatabaseYet_IsNoData_WithTheWindow()
    {
        var report = await new ModelProfileService(null, new FixedClock(Now), 7).ReportAsync(null, Token);

        Assert.Equal((7, 0), (report.Value.WindowDays, report.Value.Models.Count));
    }

    [Fact]
    public async Task FR13_AStoreFailure_IsReturned()
    {
        var store = new FakeProfiles { Failure = new Error(ErrorCode.DatabaseBusy, "busy") };

        var report = await new ModelProfileService(store, new FixedClock(Now), 30).ReportAsync(null, Token);

        Assert.Equal(ErrorCode.DatabaseBusy, report.Error.Code);
    }

    private static ModelRuleProfile Row(string model, string ruleId) => new(model, ruleId, 2, 1, Now.AddDays(-1));

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class FakeProfiles(params ModelRuleProfile[] rows) : IModelProfileStore
    {
        public List<(DateTimeOffset Now, int WindowDays)> Asked { get; } = [];

        public Error? Failure { get; init; }

        public Task<Result<IReadOnlyList<ModelRuleProfile>>> ListAsync(DateTimeOffset now, int windowDays, CancellationToken cancellationToken)
        {
            Asked.Add((now, windowDays));
            return Task.FromResult(Failure is { } failure
                ? Result<IReadOnlyList<ModelRuleProfile>>.Failure(failure)
                : Result<IReadOnlyList<ModelRuleProfile>>.Success(rows));
        }
    }
}
