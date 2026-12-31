using System.Text.Json;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Profiles.Scorecards;

namespace Tenet.Profiles.Tests.Scorecards;

// FR-26, SPEC.md §7.21 (DECISIONS W4-f T5.6-1 … T5.6-3): breaks per 100 live AI edits with the exact Poisson interval,
// in total and per rule that loads now; models under 50 AI edits are "not enough data" and in no comparison.
public sealed class ModelScorecardTests
{
    private const int WindowDays = 30;
    private static readonly DateOnly Approved = new(2026, 12, 10);

    [Fact]
    public void FR26_NoData_IsAnEmptyScorecard_WithTheWindow()
    {
        var scorecard = Compute([], []);

        Assert.Equal(WindowDays, scorecard.WindowDays);
        Assert.Empty(scorecard.Models);
        Assert.Empty(scorecard.Rules);
        Assert.Empty(scorecard.Comparisons);
    }

    [Fact]
    public void FR26_ARow_HoldsTheCounts_TheRatePer100Edits_AndTheIntervalOnTheSameScale()
    {
        var scorecard = Compute(
            [Edits("opus", 150), Edits("opus", 50, "docs/readme.md")],
            [Breaks("opus", "no-db", 4), Breaks("opus", "no-console", 1)]);

        var row = Assert.Single(scorecard.Models);
        Assert.Equal(("opus", 200, 5), (row.Model, row.Edits, row.Breaks));
        Assert.Equal(2.5, row.Rate!.Per100, 1e-9);
        Assert.Equal(0.811743, row.Rate.Low, 1e-6);
        Assert.Equal(5.834166, row.Rate.High, 1e-6);
    }

    [Theory]
    [InlineData(49, false)]
    [InlineData(50, true)]
    public void FR26_AModelUnder50Edits_HasNoRate_AndIsInNoComparison(int edits, bool enough)
    {
        var scorecard = Compute([Edits("opus", edits), Edits("sonnet", 100)], [Breaks("sonnet", "no-db", 90)], Rule("no-db"));

        Assert.Equal(enough, scorecard.Models[0].Rate is not null);
        Assert.Equal(edits, scorecard.Models[0].Edits);
        Assert.Equal(enough ? 1 : 0, scorecard.Comparisons.Count);
    }

    [Fact]
    public void FR26_AModelWithBreaksButNoLiveEdit_IsListedWithoutARate()
    {
        var scorecard = Compute([], [Breaks("opus", "no-db", 3)]);

        Assert.Equal([new ScorecardRow("opus", 0, 3, null)], scorecard.Models);
    }

    // Expected ends: 10 breaks 4.80-18.39, 20 breaks 12.22-30.89, 50 breaks 37.11-65.92, each on 100 AI edits.
    [Fact]
    public void FR26_AComparison_IsClear_OnlyWhenTheIntervalsDoNotOverlap()
    {
        var scorecard = Compute(
            [Edits("a", 100), Edits("b", 100), Edits("c", 100)],
            [Breaks("a", "no-db", 50), Breaks("b", "no-db", 10), Breaks("c", "no-db", 20)],
            Rule("no-db"));

        Assert.Equal([new("b", "a", true), new("c", "a", true), new("b", "c", false)], scorecard.Comparisons);
    }

    [Fact]
    public void FR26_ModelNames_AreComparedExactly_AndInOrdinalOrder()
    {
        var scorecard = Compute([Edits("opus", 60), Edits("Opus", 70)], [Breaks("Opus", "no-db", 1)]);

        Assert.Equal([("Opus", 70, 1), ("opus", 60, 0)], scorecard.Models.Select(row => (row.Model, row.Edits, row.Breaks)));
    }

    // Per rule: only edits to files its globs match, on or after 00:00 UTC of approved_at (T5.6-2).
    [Fact]
    public void FR26_ARulesRow_CountsOnlyMatchingFiles_SinceTheApprovalDay()
    {
        var scorecard = Compute(
            [
                Edits("opus", 1000, "src/a.ts", Approved.AddDays(-1)),
                Edits("opus", 60, "src/a.ts", Approved),
                Edits("opus", 40, "src/b.ts", Approved.AddDays(1)),
                Edits("opus", 500, "lib/a.ts", Approved),
                Edits("opus", 500, "src/a.cs", Approved),
            ],
            [Breaks("opus", "no-db", 5)],
            Rule("no-db"));

        var rule = Assert.Single(scorecard.Rules);
        var row = Assert.Single(rule.Models);
        Assert.Equal(("no-db", 100, 5, 5.0), (rule.RuleId, row.Edits, row.Breaks, Math.Round(row.Rate!.Per100, 9)));
        Assert.Equal(2100, Assert.Single(scorecard.Models).Edits);
    }

    // Owner, 2026-12-31 (T5.6-a5): a rule's breaks and AI edits cover the same period, from its approval day; the totals of
    // a model keep every break and every AI edit of the window.
    [Fact]
    public void FR26_ARulesRow_LeavesOutItsBreaksFromBeforeTheApprovalDay_ButTheTotalKeepsThem()
    {
        var scorecard = Compute(
            [Edits("opus", 100), Edits("opus", 60, day: Approved.AddDays(-1))],
            [
                Breaks("opus", "no-db", 7, Approved.AddDays(-1)),
                Breaks("opus", "no-db", 2),
                Breaks("opus", "no-db", 1, Approved.AddDays(1)),
                Breaks("sonnet", "no-db", 4, Approved.AddDays(-1)),
            ],
            Rule("no-db"));

        Assert.Equal([("opus", 100, 3)], Assert.Single(scorecard.Rules).Models.Select(row => (row.Model, row.Edits, row.Breaks)));
        Assert.Equal([("opus", 160, 10), ("sonnet", 0, 4)], scorecard.Models.Select(row => (row.Model, row.Edits, row.Breaks)));
    }

    [Fact]
    public void FR26_ARuleThatDoesNotLoadNow_HasNoRow_ButItsBreaksStayInTheTotal()
    {
        var scorecard = Compute([Edits("opus", 100)], [Breaks("opus", "deleted", 7), Breaks("opus", "no-db", 2)], Rule("no-db"));

        Assert.Equal("no-db", Assert.Single(scorecard.Rules).RuleId);
        Assert.Equal(9, Assert.Single(scorecard.Models).Breaks);
    }

    [Fact]
    public void FR26_Rules_AreInOrdinalOrder_WithOnlyTheModelsThatHaveData_AndAreLeftOutWithout()
    {
        var scorecard = Compute(
            [Edits("sonnet", 10), Edits("opus", 60), Edits("haiku", 60, "docs/readme.md")],
            [Breaks("haiku", "b-rule", 1)],
            Rule("b-rule"),
            Rule("a-rule"),
            Rule("c-rule", "other/**"));

        Assert.Equal(["a-rule", "b-rule"], scorecard.Rules.Select(rule => rule.RuleId));
        Assert.Equal(["opus", "sonnet"], scorecard.Rules[0].Models.Select(row => row.Model));
        Assert.Equal(["haiku", "opus", "sonnet"], scorecard.Rules[1].Models.Select(row => row.Model));
        Assert.Equal([false, true, false], scorecard.Rules[1].Models.Select(row => row.Rate is not null));
    }

    // T5.6-c1, the review's first case: a rule approved recently and a change of model. Both break it at 10 per 100.
    [Fact]
    public void FR26_ANewRule_AndAChangeOfModel_GiveNoClaim()
    {
        var scorecard = Compute(
            [Edits("old-model", 300, day: Approved.AddDays(-1)), Edits("old-model", 50), Edits("new-model", 100)],
            [Breaks("old-model", "no-db", 5), Breaks("new-model", "no-db", 10)],
            Rule("no-db"));

        Assert.Equal([new ScorecardComparison("new-model", "old-model", false)], scorecard.Comparisons);
        Assert.Equal([100, 350], scorecard.Models.Select(row => row.Edits));
    }

    // The review's second case: one model writes the documentation, which no rule covers.
    [Fact]
    public void FR26_EditsToFilesNoRuleCovers_GiveNoClaim()
    {
        var scorecard = Compute(
            [Edits("opus", 400, "docs/guide.md"), Edits("opus", 50), Edits("sonnet", 100)],
            [Breaks("opus", "no-db", 5), Breaks("sonnet", "no-db", 10)],
            Rule("no-db"));

        Assert.Equal([new ScorecardComparison("opus", "sonnet", false)], scorecard.Comparisons);
    }

    [Theory]
    [InlineData(49, 0)]
    [InlineData(50, 1)]
    public void FR26_AComparison_Needs50CoveredEdits_NotJust50Edits(int covered, int comparisons)
    {
        var scorecard = Compute([Edits("opus", covered), Edits("opus", 500, "docs/a.md"), Edits("sonnet", 100)], [], Rule("no-db"));

        Assert.Equal(comparisons, scorecard.Comparisons.Count);
        Assert.NotNull(scorecard.Models[0].Rate);
    }

    // Counted twice, opus would have 100 covered edits and an interval of 4.80-18.39, clear of sonnet's 21.06-44.00;
    // one rule covers sonnet's edits.
    [Fact]
    public void FR26_AnEditSeveralRulesCover_CountsOnceInTheComparison()
    {
        var scorecard = Compute(
            [Edits("opus", 50), Edits("sonnet", 100, "lib/a.ts")],
            [Breaks("opus", "a-rule", 10), Breaks("sonnet", "c-rule", 31, file: "lib/a.ts")],
            Rule("a-rule"),
            Rule("b-rule"),
            Rule("c-rule", "lib/**"));

        Assert.Equal([new ScorecardComparison("opus", "sonnet", false)], scorecard.Comparisons);
    }

    // Each rule covers by its own approval day: the older one covers the edits from before the newer one's.
    [Fact]
    public void FR26_AnEditIsCovered_WhenAnyRuleCoversItsFileOnItsDay()
    {
        var before = Approved.AddDays(-5);
        var scorecard = Compute(
            [Edits("opus", 60, day: before), Edits("sonnet", 60, day: before)], [], Rule("a-rule"), Rule("b-rule", approved: before));

        Assert.Single(scorecard.Comparisons);
    }

    // None of opus' 40 breaks is one its rule covers now, so none may weigh against its covered edits.
    [Fact]
    public void FR26_BreaksTheirRuleDoesNotCover_AreNotCompared()
    {
        var scorecard = Compute(
            [Edits("opus", 100), Edits("sonnet", 100)],
            [
                Breaks("opus", "no-db", 10, Approved.AddDays(-1)),
                Breaks("opus", "no-db", 10, file: "old/a.ts"),
                Breaks("opus", "off-rule", 10),
                Breaks("opus", "deleted", 10),
            ],
            Rule("no-db"),
            Rule("off-rule", mode: RuleMode.Shadow));

        Assert.Equal([new ScorecardComparison("opus", "sonnet", false)], scorecard.Comparisons);
        Assert.Equal(40, scorecard.Models[0].Breaks);
    }

    [Theory]
    [InlineData(RuleMode.Off)]
    [InlineData(RuleMode.Shadow)]
    public void FR26_WithNoRuleInWarnOrBlock_ThereIsNothingToCompare(RuleMode mode) =>
        Assert.Empty(Compute([Edits("opus", 100), Edits("sonnet", 100)], [], Rule("no-db", mode: mode)).Comparisons);

    private static Scorecard Compute(IReadOnlyList<ModelEditCount> edits, IReadOnlyList<ModelRuleBreaks> breaks, params RuleFile[] rules) =>
        new ModelScorecard().Compute(new ScorecardInput(WindowDays, edits, breaks, rules));

    private static ModelEditCount Edits(string model, int count, string file = "src/a.ts", DateOnly? day = null) =>
        new(model, file, day ?? Approved, count);

    private static ModelRuleBreaks Breaks(string model, string ruleId, int count, DateOnly? day = null, string file = "src/a.ts") =>
        new(model, ruleId, file, day ?? Approved, count);

    private static RuleFile Rule(string id, string glob = "src/**", RuleMode mode = RuleMode.Warn, DateOnly? approved = null) => new(
        id,
        "summary",
        "rationale",
        mode,
        [],
        new RuleBacktest(1, 0),
        "Dev",
        approved ?? Approved,
        new RuleCheck(id, AstGrepLanguages.ForFile("a.ts")!, [glob], JsonElement.Parse("""{"pattern":"x"}""")),
        null,
        "message");
}
