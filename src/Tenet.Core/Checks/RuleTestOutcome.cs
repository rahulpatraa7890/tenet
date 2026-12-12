namespace Tenet.Core.Checks;

/// <summary>
/// The result of one rule's tests (SPEC.md §5.4): how many cases it has, and each problem found, naming a case by its list
/// and 1-based index, never its text (R-ERR-5). No problem means the rule passed.
/// </summary>
public sealed record RuleTestOutcome(string RuleId, int ValidCases, int InvalidCases, IReadOnlyList<string> Problems)
{
    /// <summary>True when no problem was found.</summary>
    public bool Passed => Problems.Count == 0;
}
