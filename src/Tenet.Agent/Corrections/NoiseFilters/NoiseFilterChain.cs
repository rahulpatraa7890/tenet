using Tenet.Core.Corrections;

namespace Tenet.Agent.Corrections.NoiseFilters;

/// <summary>The noise filters in order; the first one that drops a hunk ends the chain (SPEC.md §7.2 step 3; R-PAT-6).</summary>
public sealed class NoiseFilterChain(IReadOnlyList<INoiseFilter> filters) : INoiseFilter
{
    /// <summary>The filters, in the order they run.</summary>
    public IReadOnlyList<INoiseFilter> Filters { get; } = filters;

    /// <inheritdoc/>
    public bool Drops(CandidateHunk hunk) => Filters.Any(filter => filter.Drops(hunk));
}
