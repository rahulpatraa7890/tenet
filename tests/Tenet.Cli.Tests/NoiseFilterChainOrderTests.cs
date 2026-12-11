using Tenet.Agent.Corrections.NoiseFilters;

namespace Tenet.Cli.Tests;

/// <summary>The composition root builds the noise filter chain in SPEC.md §7.2's order (R-PAT-6).</summary>
public sealed class NoiseFilterChainOrderTests
{
    [Fact]
    public void TheChain_RunsTheFiltersInSpecOrder()
    {
        var chain = CompositionRoot.CreateNoiseFilterChain(maxCorrectionLines: 40);

        Assert.Equal(
            [typeof(IdenticalFilter), typeof(FormattingOnlyFilter), typeof(AiAuthoredFilter), typeof(SizeFilter), typeof(DuplicatePatchFilter)],
            chain.Filters.Select(f => f.GetType()));
    }
}
