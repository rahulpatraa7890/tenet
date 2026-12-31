namespace Tenet.Core.Profiles;

/// <summary>
/// The rows of one rule that loads now (SPEC.md §7.21): AI edits are those to files the rule applies to, made on or after
/// its approval date. Only models with such an AI edit or a break of the rule have a row.
/// </summary>
public sealed record RuleScorecard(string RuleId, IReadOnlyList<ScorecardRow> Models);
