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
        var span = Locate(["b", "c"], ["a", "b", "c", "d"]);

        Assert.Equal(new LineSpan(1, 2), span);
    }

    [Fact]
    public void FR04_ARegionWithAChangedMiddleLine_SpansFromFirstToLastMatchedLine()
    {
        var span = Locate(["b", "c", "d"], ["a", "b", "X", "d", "e"]);

        Assert.Equal(new LineSpan(1, 3), span);
    }

    [Fact]
    public void FR04_ARegionMostlyRewritten_IsGone()
    {
        var span = Locate(["one", "two", "three"], ["one", "x", "y", "z"]);

        Assert.Null(span);
    }

    // DECISIONS P2-29 (f): the span is widened by the region's unmatched ends, so a changed first or last line is
    // compared with the committed line in its place.
    [Fact]
    public void FR04_ChangedFirstAndLastLines_AreInsideTheSpan()
    {
        var span = Locate(["a", "b", "c", "d", "e"], ["k", "x", "b", "c", "d", "y", "k"]);

        Assert.Equal(new LineSpan(1, 5), span);
    }

    [Fact]
    public void TheWidenedSpan_IsClampedToTheFile()
    {
        Assert.Equal(new LineSpan(0, 1), Locate(["a", "b", "c", "d"], ["b", "c"]));
    }

    [Fact]
    public void ExactlyHalfTheNonBlankLinesMatched_IsAccepted()
    {
        var span = Locate(["one", "two"], ["zero", "one", "x"]);

        Assert.Equal(new LineSpan(1, 2), span);
    }

    [Fact]
    public void BlankLines_DoNotCountTowardsTheHalf()
    {
        var span = Locate(["", "one", "", "two", ""], ["one", "x"]);

        Assert.Equal(new LineSpan(0, 1), span);
    }

    [Fact]
    public void MatchedBlankLinesAlone_DoNotKeepARegion()
    {
        var span = Locate(["one", "", "two"], ["x", "", "y"]);

        Assert.Null(span);
    }

    [Fact]
    public void ARegionNotInTheFile_IsGone()
    {
        Assert.Null(Locate(["a", "b"], ["x", "y"]));
    }

    [Fact]
    public void AnEmptyFile_HasNoRegion()
    {
        Assert.Null(Locate(["a"], []));
    }

    [Fact]
    public void AnEmptyRegion_IsGone()
    {
        Assert.Null(Locate([], ["a"]));
    }

    [Fact]
    public void LinesAreMatchedInOrder()
    {
        var span = Locate(["a", "b", "c"], ["c", "x", "a", "b"]);

        Assert.Equal(new LineSpan(2, 3), span);
    }

    [Fact]
    public void ARegionCommittedTwice_IsFoundDeterministically()
    {
        string[] file = ["a", "b", "x", "a", "b"];

        Assert.Equal(Locate(["a", "b"], file), Locate(["a", "b"], file));
        Assert.NotNull(Locate(["a", "b"], file));
    }

    [Fact]
    public void ALargeFile_IsAlignedQuickly()
    {
        var file = Enumerable.Range(0, 100_000).Select(i => i % 10 == 0 ? "}" : $"line {i};").ToArray();
        string[] region = ["line 50001;", "line 50002;", "changed;", "line 50004;"];

        var span = Locate(region, file);

        Assert.Equal(new LineSpan(50_001, 50_004), span);
    }

    // DECISIONS P2-29 (g): a region search over the equal line pair limit is not run.
    [Fact]
    public void MoreEqualLinePairsThanTheLimit_IsTooLarge()
    {
        var span = RegionLocator.Find(["}", "}", "a"], ["}", "}", "a"], maxEqualLinePairs: 4, out var tooLarge);

        Assert.Null(span);
        Assert.True(tooLarge);
    }

    [Fact]
    public void EqualLinePairsAtTheLimit_AreSearched()
    {
        var span = RegionLocator.Find(["}", "}", "a"], ["}", "}", "a"], maxEqualLinePairs: 5, out var tooLarge);

        Assert.Equal(new LineSpan(0, 2), span);
        Assert.False(tooLarge);
    }

    private static LineSpan? Locate(IReadOnlyList<string> regionLines, IReadOnlyList<string> fileLines) =>
        RegionLocator.Find(regionLines, fileLines, long.MaxValue, out _);
}
