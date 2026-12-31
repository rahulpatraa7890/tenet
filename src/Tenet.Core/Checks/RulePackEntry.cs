namespace Tenet.Core.Checks;

/// <summary>
/// One item of the <c>rules</c> list of a rule pack that was read (SPEC.md §5.8; DECISIONS P3-13 (4)): its 1-based
/// position, its id when that is a slug, and either the rule or the problem that refuses it. A problem names a line and a
/// column, never a value.
/// </summary>
/// <param name="Position">The 1-based position of the item in <c>rules</c>.</param>
/// <param name="RuleId">The item's id when it is a valid slug, else null.</param>
/// <param name="Rule">The rule, or null when the item is refused.</param>
/// <param name="Problem">Why the item is refused, or null.</param>
public sealed record RulePackEntry(int Position, string? RuleId, PackedRule? Rule, string? Problem);
