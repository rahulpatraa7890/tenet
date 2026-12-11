using Tenet.Agent.Corrections.NoiseFilters;

namespace Tenet.Agent.Tests.Corrections.NoiseFilters;

/// <summary><c>IdenticalFilter</c>: committed lines equal AI lines (SPEC.md §7.2 step 3).</summary>
public sealed class IdenticalFilterTests
{
    private readonly IdenticalFilter filter = new();

    [Fact]
    public void FR04_CommittedLinesEqualAiLines_AreDropped()
    {
        var hunk = Hunks.Of(["const a = 1;", "return a;"], ["const a = 1;", "return a;"]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void FR04_ARealChange_IsKept()
    {
        var hunk = Hunks.Of(["const a = 1;"], ["const a = 2;"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void ACaseOnlyChange_IsKept_BecauseTheComparisonIsOrdinal()
    {
        var hunk = Hunks.Of(["const A = 1;"], ["const a = 1;"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void AnAddedLine_IsKept()
    {
        var hunk = Hunks.Of(["a"], ["a", "b"]);

        Assert.False(filter.Drops(hunk));
    }
}
