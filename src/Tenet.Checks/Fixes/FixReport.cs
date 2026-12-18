using Tenet.Core.Checks;

namespace Tenet.Checks.Fixes;

/// <summary>
/// What one <c>tenet fix</c> did (SPEC.md §7.19; DECISIONS W4-f T4.15-5): the rule files that did not load (the others were
/// still used), the notices to show (hit filter notices, named files skipped), the files fixed (or that would be, under
/// <c>--dry-run</c>) in path order, and the files that could not be fixed. <see cref="UnknownRule"/> is set when
/// <c>--rule</c> names no loaded rule; then nothing was done.
/// </summary>
public sealed record FixReport(
    IReadOnlyList<RuleFileFailure> RuleFileFailures,
    IReadOnlyList<HitFilterNotice> Notices,
    IReadOnlyList<FixedFile> Fixed,
    IReadOnlyList<FixFailure> Failed)
{
    /// <summary>True when <c>--rule</c> named a rule that is not loaded.</summary>
    public bool UnknownRule { get; init; }
}
