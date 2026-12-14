using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Checks.HitFilters;

/// <summary>
/// Keeps only hits on changed lines when the run has changed lines; without them (<c>--all</c>, or
/// <c>checks.changed_lines_only: false</c>) keeps every hit (SPEC.md §7.8 step 3; R-PAT-6).
/// </summary>
public sealed class ChangedLinesFilter : IHitFilter
{
    /// <inheritdoc/>
    public HitFilterOutcome Filter(IReadOnlyList<Hit> hits, HitFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentNullException.ThrowIfNull(context);

        return context.ChangedLines is { } changed
            ? HitFilterOutcome.KeepAll([.. hits.Where(hit => changed.Contains(hit.File, hit.Line))])
            : HitFilterOutcome.KeepAll(hits);
    }
}
