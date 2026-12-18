using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Checks.HitFilters;

/// <summary>
/// The hit filters in order (SPEC.md §7.8 step 3; R-PAT-6): each one gets the hits the one before it kept; what they
/// suppress and their notices add up, in filter order.
/// </summary>
public sealed class HitFilterChain(IReadOnlyList<IHitFilter> filters) : IHitFilter
{
    /// <summary>The filters, in the order they run.</summary>
    public IReadOnlyList<IHitFilter> Filters { get; } = filters;

    /// <inheritdoc/>
    public HitFilterOutcome Filter(IReadOnlyList<Hit> hits, HitFilterContext context)
    {
        var kept = hits;
        var suppressed = new List<SuppressedHit>();
        var notices = new List<HitFilterNotice>();
        foreach (var filter in Filters)
        {
            var outcome = filter.Filter(kept, context);
            kept = outcome.Kept;
            suppressed.AddRange(outcome.Suppressed);
            notices.AddRange(outcome.Notices);
        }

        return new HitFilterOutcome(kept, suppressed, notices);
    }
}
