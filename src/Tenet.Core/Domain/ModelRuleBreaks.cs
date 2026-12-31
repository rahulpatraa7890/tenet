namespace Tenet.Core.Domain;

/// <summary>
/// One model's breaks of one rule last seen on one UTC day, counted as model profiles count them (SPEC.md §7.9, §7.21).
/// </summary>
public sealed record ModelRuleBreaks(string Model, string RuleId, DateOnly Day, int Breaks);
