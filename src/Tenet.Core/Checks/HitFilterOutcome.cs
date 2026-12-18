using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>
/// The result of a hit filter (SPEC.md §7.8 step 3): the hits kept, in their given order; the hits a <c>tenet-ignore</c>
/// comment suppressed, which the check runner records with status <c>suppressed</c>; and the notices to show.
/// </summary>
public sealed record HitFilterOutcome(IReadOnlyList<Hit> Kept, IReadOnlyList<SuppressedHit> Suppressed, IReadOnlyList<HitFilterNotice> Notices)
{
    /// <summary>Every hit kept, nothing suppressed, no notice.</summary>
    public static HitFilterOutcome KeepAll(IReadOnlyList<Hit> hits) => new(hits, [], []);
}
