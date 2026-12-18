using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Checks.Fixes;

/// <summary>
/// What <see cref="FixHitFinder"/> found: the hits <c>tenet fix</c> fixes, the hit filters' notices, and the rules it may
/// fix (effective mode <c>warn</c> or <c>block</c>, with a fix).
/// </summary>
public sealed record FixHits(IReadOnlyList<Hit> Hits, IReadOnlyList<HitFilterNotice> Notices, IReadOnlyList<RuleFile> Rules);
