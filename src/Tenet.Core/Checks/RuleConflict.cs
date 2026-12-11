namespace Tenet.Core.Checks;

/// <summary>
/// An approved rule that hits a candidate's valid example (SPEC.md §7.7; DECISIONS P3-8): the rule's id, the 0-based index
/// of the valid example and the 1-based line in it.
/// </summary>
public sealed record RuleConflict(string RuleId, int ExampleIndex, int Line);
