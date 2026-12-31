namespace Tenet.Core.Domain;

/// <summary>One model's breaks of one rule in the scorecard's window, counted as model profiles count them (SPEC.md §7.9, §7.21).</summary>
public sealed record ModelRuleBreaks(string Model, string RuleId, int Breaks);
