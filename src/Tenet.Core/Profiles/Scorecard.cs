namespace Tenet.Core.Profiles;

/// <summary>
/// The model scorecard over the last <c>WindowDays</c> days (SPEC.md §7.21): one row per model over all rules, the same
/// per rule that loads now, and one comparison per pair of models with enough covered AI edits. All lists are empty
/// without data.
/// </summary>
public sealed record Scorecard(
    int WindowDays, IReadOnlyList<ScorecardRow> Models, IReadOnlyList<RuleScorecard> Rules, IReadOnlyList<ScorecardComparison> Comparisons);
