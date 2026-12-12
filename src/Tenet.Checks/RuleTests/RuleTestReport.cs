using Tenet.Core.Checks;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// The result of <c>tenet rule test</c> (SPEC.md §5.4; DECISIONS P3-3 b, e): one outcome per tested rule in id order,
/// the rule files that did not load, and the other test problems (a test file with no rule, a test file or tests folder
/// that did not load, an unknown rule id). Every message names files, rules and cases, never a case's text (R-ERR-5).
/// </summary>
public sealed record RuleTestReport(
    IReadOnlyList<RuleTestOutcome> Rules, IReadOnlyList<string> RuleFileProblems, IReadOnlyList<string> TestProblems)
{
    /// <summary>True when every rule passed and nothing else was wrong.</summary>
    public bool Passed => Rules.All(rule => rule.Passed) && RuleFileProblems.Count == 0 && TestProblems.Count == 0;
}
