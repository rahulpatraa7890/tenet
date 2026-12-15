namespace Tenet.Core.Checks;

/// <summary>
/// What a check run found (SPEC.md §7.8 step 5): the warn and block violations to show, by file (ordinal), line and rule
/// id (ordinal), shadow ones left out; the hit filters' notices; the unused suppressions (only under <c>--all</c>); and
/// the ids of the rules the run checked, whose health is evaluated next (SPEC.md §7.12).
/// </summary>
public sealed record CheckRunResult(
    IReadOnlyList<ReportedViolation> Reported,
    IReadOnlyList<HitFilterNotice> Notices,
    IReadOnlyList<UnusedSuppression> UnusedSuppressions,
    IReadOnlyList<string> CheckedRuleIds);
