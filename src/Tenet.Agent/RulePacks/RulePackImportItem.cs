namespace Tenet.Agent.RulePacks;

/// <summary>
/// What became of one rule of an imported pack (SPEC.md §7.20 step 5; DECISIONS P3-13 (10)): its 1-based position and,
/// when it is a slug, its id in the pack; then either the candidate stored for it, with the id it got here and the reason
/// its fix was dropped (if it was), or the reason it was refused. A reason never holds a value from the pack.
/// </summary>
/// <param name="Position">The rule's 1-based position in the pack.</param>
/// <param name="SourceRuleId">The rule's id in the pack when it is a slug, else null.</param>
/// <param name="CandidateId">The stored candidate's id, or null when the rule was refused.</param>
/// <param name="RuleId">The candidate's rule id here (the source id, or it with a numbered suffix), or null.</param>
/// <param name="Refusal">Why the rule was refused, or null.</param>
/// <param name="FixDropped">Why the rule's fix was dropped, or null.</param>
public sealed record RulePackImportItem(
    int Position, string? SourceRuleId, long? CandidateId, string? RuleId, string? Refusal, string? FixDropped);
