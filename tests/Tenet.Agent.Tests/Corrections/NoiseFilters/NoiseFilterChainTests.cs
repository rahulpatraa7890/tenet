using Tenet.Agent.Corrections.NoiseFilters;
using Tenet.Core.Corrections;

namespace Tenet.Agent.Tests.Corrections.NoiseFilters;

/// <summary>The chain runs its filters in order; any filter may drop the hunk (SPEC.md §7.2 step 3; R-PAT-6).</summary>
public sealed class NoiseFilterChainTests
{
    [Fact]
    public void AHunkNoFilterDrops_IsKept()
    {
        var chain = new NoiseFilterChain([new Fixed(false), new Fixed(false)]);

        Assert.False(chain.Drops(Hunks.Of(["a"], ["b"])));
    }

    [Fact]
    public void AnyFilterThatDrops_DropsTheHunk_AndLaterFiltersAreNotAsked()
    {
        var later = new Fixed(false);
        var chain = new NoiseFilterChain([new Fixed(false), new Fixed(true), later]);

        Assert.True(chain.Drops(Hunks.Of(["a"], ["b"])));
        Assert.Equal(0, later.Calls);
    }

    [Fact]
    public void AnEmptyChain_KeepsEveryHunk()
    {
        Assert.False(new NoiseFilterChain([]).Drops(Hunks.Of(["a"], ["b"])));
    }

    [Fact]
    public void Filters_AreTheOnesGiven_InOrder()
    {
        INoiseFilter first = new Fixed(false);
        INoiseFilter second = new Fixed(false);

        Assert.Equal([first, second], new NoiseFilterChain([first, second]).Filters);
    }

    private sealed class Fixed(bool drops) : INoiseFilter
    {
        public int Calls { get; private set; }

        public bool Drops(CandidateHunk hunk)
        {
            Calls++;
            return drops;
        }
    }
}
