using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Profiles;

namespace Tenet.Profiles.Scorecards;

/// <summary>
/// The scorecard of SPEC.md §7.21 (FR-26; DECISIONS W4-f T5.6-1 … T5.6-3), computed from counts already read: it does no
/// I/O. Model names and rule ids are compared exactly.
/// </summary>
public sealed class ModelScorecard : IModelScorecard
{
    private const int MinimumEdits = 50;
    private const double Per = 100;

    /// <inheritdoc />
    public Scorecard Compute(ScorecardInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        // A rule in off or shadow mode records no break, so a row of 0 breaks would mislead (T5.6-b2), and it covers nothing.
        var active = input.Rules
            .Where(rule => rule.Mode >= RuleMode.Warn)
            .OrderBy(rule => rule.Id, StringComparer.Ordinal)
            .Select(rule => (Rule: rule, Matcher: RuleFileMatcher.For(rule.Check)))
            .ToList();
        var editsByFile = input.Edits.ToLookup(edit => edit.File, StringComparer.Ordinal);
        return new Scorecard(
            input.WindowDays,
            Rows(input.Edits, input.Breaks),
            RuleRows(active, editsByFile, input.Breaks),
            Comparisons(Rows(CoveredEdits(active, editsByFile), CoveredBreaks(active, input.Breaks))));
    }

    private static List<RuleScorecard> RuleRows(
        List<(RuleFile Rule, RuleFileMatcher Matcher)> active,
        ILookup<string, ModelEditCount> editsByFile,
        IReadOnlyList<ModelRuleBreaks> breaks)
    {
        var breaksByRule = breaks.ToLookup(entry => entry.RuleId, StringComparer.Ordinal);
        return
        [
            .. active
                .Select(entry => new RuleScorecard(entry.Rule.Id, Rows(
                    CoveredEdits([entry], editsByFile),
                    breaksByRule[entry.Rule.Id].Where(found => found.Day >= entry.Rule.ApprovedAt))))
                .Where(rule => rule.Models.Count > 0),
        ];
    }

    // The edits one of the rules covers (T5.6-c1): to a file it applies to, on or after its approval day (T5.6-2). An edit
    // counts once: the earliest approval among the rules that match its file decides. Each file is matched once per rule.
    private static IEnumerable<ModelEditCount> CoveredEdits(
        IReadOnlyList<(RuleFile Rule, RuleFileMatcher Matcher)> rules, ILookup<string, ModelEditCount> editsByFile) =>
        editsByFile.SelectMany(file =>
        {
            var approved = rules.Where(entry => entry.Matcher.Matches(file.Key)).Select(entry => entry.Rule.ApprovedAt).ToList();
            return approved.Count == 0 ? [] : file.Where(edit => edit.Day >= approved.Min());
        });

    // The breaks their own rule covers, so that they and the covered edits are of the same files and days (T5.6-c1).
    private static IEnumerable<ModelRuleBreaks> CoveredBreaks(
        List<(RuleFile Rule, RuleFileMatcher Matcher)> active, IReadOnlyList<ModelRuleBreaks> breaks)
    {
        var rules = active.ToDictionary(entry => entry.Rule.Id, StringComparer.Ordinal);
        return breaks.Where(found =>
            rules.TryGetValue(found.RuleId, out var entry) && found.Day >= entry.Rule.ApprovedAt && entry.Matcher.Matches(found.File));
    }

    private static List<ScorecardRow> Rows(IEnumerable<ModelEditCount> edits, IEnumerable<ModelRuleBreaks> breaks)
    {
        var editsByModel = edits.ToLookup(edit => edit.Model, edit => edit.Edits, StringComparer.Ordinal);
        var breaksByModel = breaks.ToLookup(entry => entry.Model, entry => entry.Breaks, StringComparer.Ordinal);
        return
        [
            .. editsByModel.Select(model => model.Key)
                .Union(breaksByModel.Select(model => model.Key), StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(model => Row(model, editsByModel[model].Sum(), breaksByModel[model].Sum())),
        ];
    }

    private static ScorecardRow Row(string model, int edits, int breaks)
    {
        if (edits < MinimumEdits)
        {
            return new ScorecardRow(model, edits, breaks, null);
        }

        var (low, high) = PoissonInterval.Of(breaks);
        return new ScorecardRow(model, edits, breaks, new ScorecardRate(breaks * Per / edits, low * Per / edits, high * Per / edits));
    }

    private static List<ScorecardComparison> Comparisons(List<ScorecardRow> models)
    {
        var comparisons = new List<ScorecardComparison>();
        for (var i = 0; i < models.Count; i++)
        {
            for (var j = i + 1; j < models.Count; j++)
            {
                if (models[i].Rate is { } first && models[j].Rate is { } second)
                {
                    comparisons.Add(Compare(models[i].Model, first, models[j].Model, second));
                }
            }
        }

        return comparisons;
    }

    // Intervals that only touch count as overlapping.
    private static ScorecardComparison Compare(string firstModel, ScorecardRate first, string secondModel, ScorecardRate second) =>
        second.High < first.Low
            ? new ScorecardComparison(secondModel, firstModel, true)
            : new ScorecardComparison(firstModel, secondModel, first.High < second.Low);
}
