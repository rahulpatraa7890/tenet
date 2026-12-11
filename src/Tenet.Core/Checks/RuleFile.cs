using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>
/// One rule file <c>.tenet/rules/&lt;id&gt;.yml</c> as it loaded (SPEC.md §5.3): every field of the file, already
/// validated. <see cref="Check"/> is what a check engine receives; <c>check.engine</c> is always <c>ast-grep</c> in v1 and
/// <see cref="Fix"/> is the optional <c>check.fix</c>.
/// </summary>
public sealed record RuleFile(
    string Id,
    string Summary,
    string Rationale,
    RuleMode Mode,
    IReadOnlyList<RuleOrigin> LearnedFrom,
    RuleBacktest Backtest,
    string ApprovedBy,
    DateOnly ApprovedAt,
    RuleCheck Check,
    string? Fix,
    string Message);
