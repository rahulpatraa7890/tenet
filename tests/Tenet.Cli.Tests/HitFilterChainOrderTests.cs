using Tenet.Checks.HitFilters;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Tests;

/// <summary>The composition root builds the hit filter chain in SPEC.md §7.8 step 3's order (R-PAT-6).</summary>
public sealed class HitFilterChainOrderTests
{
    [Fact]
    public void TheChain_RunsChangedLinesFirst_ThenSuppression()
    {
        var chain = CompositionRoot.CreateHitFilterChain(Redactor.Create([]).Value);

        Assert.Equal([typeof(ChangedLinesFilter), typeof(SuppressionFilter)], chain.Filters.Select(f => f.GetType()));
    }
}
