using Tenet.Agent.Corrections;

namespace Tenet.Agent.Tests.Corrections;

/// <summary>
/// Finding an edited region in the committed file: line-based LCS alignment; the span runs from the first to the last
/// matched line and needs at least half the region's non-blank lines matched (SPEC.md §7.2 "The same region").
/// </summary>
public sealed class RegionLocatorTests
{
    [Fact]
    public void FR04_ARegionCommittedUnchanged_IsFoundAtItsLines()
    {
        var span = RegionLocator.Find(["b", "c"], ["a", "b", "c", "d"]);

        Assert.Equal(new LineSpan(1, 2), span);
    }

    [Fact]
    public void FR04_ARegionWithAChangedMiddleLine_SpansFromFirstToLastMatchedLine()
    {
        var span = RegionLocator.Find(["b", "c", "d"], ["a", "b", "X", "d", "e"]);

        Assert.Equal(new LineSpan(1, 3), span);
    }

    [Fact]
    public void FR04_ARegionMostlyRewritten_IsGone()
    {
        var span = RegionLocator.Find(["one", "two", "three"], ["one", "x", "y", "z"]);

        Assert.Null(span);
    }

    // DECISIONS P2-29 (f): the span is widened by the region's unmatched ends, so a changed first or last line is
    // compared with the committed line in its place.
    [Fact]
    public void FR04_ChangedFirstAndLastLines_AreInsideTheSpan()
    {
        var span = RegionLocator.Find(["a", "b", "c", "d", "e"], ["k", "x", "b", "c", "d", "y", "k"]);

        Assert.Equal(new LineSpan(1, 5), span);
    }

    [Fact]
    public void TheWidenedSpan_IsClampedToTheFile()
    {
        Assert.Equal(new LineSpan(0, 1), RegionLocator.Find(["a", "b", "c", "d"], ["b", "c"]));
    }

    [Fact]
    public void ExactlyHalfTheNonBlankLinesMatched_IsAccepted()
    {
        var span = RegionLocator.Find(["one", "two"], ["zero", "one", "x"]);

        Assert.Equal(new LineSpan(1, 2), span);
    }

    [Fact]
    public void BlankLines_DoNotCountTowardsTheHalf()
    {
        var span = RegionLocator.Find(["", "one", "", "two", ""], ["one", "x"]);

        Assert.Equal(new LineSpan(0, 1), span);
    }

    [Fact]
    public void MatchedBlankLinesAlone_DoNotKeepARegion()
    {
        var span = RegionLocator.Find(["one", "", "two"], ["x", "", "y"]);

        Assert.Null(span);
    }

    [Fact]
    public void ARegionNotInTheFile_IsGone()
    {
        Assert.Null(RegionLocator.Find(["a", "b"], ["x", "y"]));
    }

    [Fact]
    public void AnEmptyFile_HasNoRegion()
    {
        Assert.Null(RegionLocator.Find(["a"], []));
    }

    [Fact]
    public void AnEmptyRegion_IsGone()
    {
        Assert.Null(RegionLocator.Find([], ["a"]));
    }

    [Fact]
    public void LinesAreMatchedInOrder()
    {
        var span = RegionLocator.Find(["a", "b", "c"], ["c", "x", "a", "b"]);

        Assert.Equal(new LineSpan(2, 3), span);
    }

    [Fact]
    public void ARegionCommittedTwice_IsFoundDeterministically()
    {
        string[] file = ["a", "b", "x", "a", "b"];

        Assert.Equal(RegionLocator.Find(["a", "b"], file), RegionLocator.Find(["a", "b"], file));
        Assert.NotNull(RegionLocator.Find(["a", "b"], file));
    }

    [Fact]
    public void ALargeFile_IsAlignedQuickly()
    {
        var file = Enumerable.Range(0, 100_000).Select(i => i % 10 == 0 ? "}" : $"line {i};").ToArray();
        string[] region = ["line 50001;", "line 50002;", "changed;", "line 50004;"];

        var span = RegionLocator.Find(region, file);

        Assert.Equal(new LineSpan(50_001, 50_004), span);
    }
}
