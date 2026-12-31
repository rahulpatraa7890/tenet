using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Checks.HitFilters;

/// <summary>
/// The suppression link of an agent hook's chain (SPEC.md §7.8 Details; DECISIONS W4-f T4.6-3 (a); R-PAT-6, Decorator): a
/// <c>tenet-ignore</c> comment on a line the current edit wrote is not honoured, so an AI cannot suppress its own
/// violation; the hit is kept, with a notice for the log. Suppressions on lines the edit did not write still count.
/// Pre-commit and <c>tenet check</c> use the plain <see cref="SuppressionFilter"/>.
/// </summary>
public sealed class EditWrittenSuppressionGuard : IHitFilter
{
    private readonly IHitFilter suppression;
    private readonly ChangedLines edit;

    /// <summary>Guards <paramref name="suppression"/> against comments on the lines of <paramref name="edit"/>.</summary>
    public EditWrittenSuppressionGuard(IHitFilter suppression, ChangedLines edit)
    {
        ArgumentNullException.ThrowIfNull(suppression);
        ArgumentNullException.ThrowIfNull(edit);
        this.suppression = suppression;
        this.edit = edit;
    }

    /// <inheritdoc/>
    public HitFilterOutcome Filter(IReadOnlyList<Hit> hits, HitFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(hits);
        var outcome = suppression.Filter(hits, context);

        // The comment of a suppressed hit on line N is on line N-1 (SPEC.md §7.8 step 3).
        var notHonoured = outcome.Suppressed.Where(entry => edit.Contains(entry.Hit.File, entry.Hit.Line - 1)).ToList();
        if (notHonoured.Count == 0)
        {
            return outcome;
        }

        // Kept hits stay in their given order: the check runner pairs them with their keys in that order.
        var keep = new Dictionary<Hit, int>();
        foreach (var hit in outcome.Kept.Concat(notHonoured.Select(entry => entry.Hit)))
        {
            keep[hit] = keep.GetValueOrDefault(hit) + 1;
        }

        var kept = new List<Hit>();
        foreach (var hit in hits)
        {
            if (keep.TryGetValue(hit, out var count) && count > 0)
            {
                keep[hit] = count - 1;
                kept.Add(hit);
            }
        }

        var notices = outcome.Notices
            .Concat(notHonoured.Select(entry => new HitFilterNotice(
                entry.Hit.File, entry.Hit.Line, $"suppression for {entry.Hit.RuleId} was written in this edit; not honoured")))
            .ToList();
        return new HitFilterOutcome(kept, [.. outcome.Suppressed.Where(entry => !edit.Contains(entry.Hit.File, entry.Hit.Line - 1))], notices);
    }
}
