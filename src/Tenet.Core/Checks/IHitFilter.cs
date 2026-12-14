namespace Tenet.Core.Checks;

/// <summary>
/// One link of the hit filter chain of a check run: keeps or drops hits for one reason (SPEC.md §7.8 step 3; R-PAT-6).
/// The chain runs changed lines first, then suppression.
/// </summary>
public interface IHitFilter
{
    /// <summary>The hits of <paramref name="hits"/> this filter keeps, with what it suppressed and its notices.</summary>
    HitFilterOutcome Filter(IReadOnlyList<Domain.Hit> hits, HitFilterContext context);
}
