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
        var models = Rows(input.Edits, input.Breaks);
        return new Scorecard(input.WindowDays, models, RuleRows(input), Comparisons(models));
    }

    // A rule in off or shadow mode records no break, so a row of 0 breaks would mislead (T5.6-b2).
    private static List<RuleScorecard> RuleRows(ScorecardInput input)
    {
        var editsByFile = input.Edits.ToLookup(edit => edit.File, StringComparer.Ordinal);
        var breaksByRule = input.Breaks.ToLookup(entry => entry.RuleId, StringComparer.Ordinal);
        return
        [
            .. input.Rules
                .Where(rule => rule.Mode >= RuleMode.Warn)
                .OrderBy(rule => rule.Id, StringComparer.Ordinal)
                .Select(rule => new RuleScorecard(rule.Id, Rows(
                    EditsUnder(rule, editsByFile),
                    breaksByRule[rule.Id].Where(entry => entry.Day >= rule.ApprovedAt))))
                .Where(rule => rule.Models.Count > 0),
        ];
    }

    // The edits a rule could have been broken by: to files it applies to, on or after its approval day (T5.6-2); its
    // breaks are limited to the same days (T5.6-a5). Each file is matched once per rule, however many edits it has.
    private static IEnumerable<ModelEditCount> EditsUnder(RuleFile rule, ILookup<string, ModelEditCount> editsByFile)
    {
        var matcher = RuleFileMatcher.For(rule.Check);
        return editsByFile
            .Where(file => matcher.Matches(file.Key))
            .SelectMany(file => file)
            .Where(edit => edit.Day >= rule.ApprovedAt);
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
