namespace Tenet.Core.Checks;

/// <summary>
/// One rule of a rule pack (SPEC.md §5.8; FR-25): the parts of an approved rule that travel to another repository, its
/// id, summary, rationale, check (with the optional fix), message and test cases. <see cref="Check"/> carries the id as
/// its rule id. The mode, approval, backtest and origin stay in the exporting repository (§7.20 step 1).
/// </summary>
/// <param name="Id">The rule's id, a slug.</param>
/// <param name="Summary">The one-line summary.</param>
/// <param name="Rationale">Why the rule exists.</param>
/// <param name="Check">The language, globs and ast-grep rule object.</param>
/// <param name="Fix">The ast-grep fix template, or null.</param>
/// <param name="Message">How to fix a hit.</param>
/// <param name="Valid">Code the rule must not hit.</param>
/// <param name="Invalid">Code the rule must hit.</param>
public sealed record PackedRule(
    string Id,
    string Summary,
    string Rationale,
    RuleCheck Check,
    string? Fix,
    string Message,
    IReadOnlyList<string> Valid,
    IReadOnlyList<string> Invalid);
