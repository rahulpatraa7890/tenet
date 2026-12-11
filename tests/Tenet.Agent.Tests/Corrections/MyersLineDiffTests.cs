using Tenet.Agent.Corrections;

namespace Tenet.Agent.Tests.Corrections;

/// <summary>The hand-written Myers line diff of silent corrections (SPEC.md §7.2 "Line diff").</summary>
public sealed class MyersLineDiffTests
{
    [Fact]
    public void EqualTexts_GiveNoHunks()
    {
        Assert.Empty(Diff(["a", "b"], ["a", "b"]));
    }

    [Fact]
    public void BothEmpty_GiveNoHunks()
    {
        Assert.Empty(Diff([], []));
    }

    [Fact]
    public void OneChangedLine_IsOneHunk_WithItsPositions()
    {
        var hunk = Assert.Single(Diff(["a", "b", "c"], ["a", "x", "c"]));

        Assert.Equal(new LineHunk(1, ["b"], 1, ["x"]), hunk, LineHunkComparer.Instance);
    }

    [Fact]
    public void AnInsertion_HasNoOldLines()
    {
        var hunk = Assert.Single(Diff(["a", "c"], ["a", "b", "c"]));

        Assert.Equal(new LineHunk(1, [], 1, ["b"]), hunk, LineHunkComparer.Instance);
    }

    [Fact]
    public void ADeletion_HasNoNewLines()
    {
        var hunk = Assert.Single(Diff(["a", "b", "c"], ["a", "c"]));

        Assert.Equal(new LineHunk(1, ["b"], 1, []), hunk, LineHunkComparer.Instance);
    }

    [Fact]
    public void ChangesSeparatedByAnEqualLine_AreTwoHunks_InOrder()
    {
        var hunks = Diff(["a", "b", "c", "d"], ["x", "b", "c", "y"]);

        Assert.Equal(
            [new LineHunk(0, ["a"], 0, ["x"]), new LineHunk(3, ["d"], 3, ["y"])],
            hunks,
            LineHunkComparer.Instance);
    }

    [Fact]
    public void AdjacentDeletesAndInserts_AreOneHunk()
    {
        var hunk = Assert.Single(Diff(["k", "a", "b", "k"], ["k", "x", "y", "z", "k"]));

        Assert.Equal(new LineHunk(1, ["a", "b"], 1, ["x", "y", "z"]), hunk, LineHunkComparer.Instance);
    }

    [Fact]
    public void EverythingReplaced_IsOneHunk()
    {
        var hunk = Assert.Single(Diff(["a", "b"], ["c"]));

        Assert.Equal(new LineHunk(0, ["a", "b"], 0, ["c"]), hunk, LineHunkComparer.Instance);
    }

    [Fact]
    public void TheDiff_IsMinimal()
    {
        var hunks = Diff(["a", "b", "c", "a", "b", "b", "a"], ["c", "b", "a", "b", "a", "c"]);

        var changed = hunks.Sum(h => h.OldLines.Count + h.NewLines.Count);
        Assert.Equal(5, changed);
    }

    [Fact]
    public void TheDiff_IsDeterministic()
    {
        string[] old = ["a", "b", "a", "b"];
        string[] @new = ["b", "a", "b", "a"];

        Assert.Equal(Diff(old, @new), Diff(old, @new), LineHunkComparer.Instance);
    }

    [Fact]
    public void ApplyingTheHunks_TurnsOldIntoNew()
    {
        string[] old = ["1", "2", "3", "4", "5", "6", "7"];
        string[] @new = ["0", "1", "3", "x", "5", "7", "8"];

        var result = new List<string>();
        var at = 0;
        foreach (var hunk in Diff(old, @new))
        {
            result.AddRange(old[at..hunk.OldStart]);
            result.AddRange(hunk.NewLines);
            at = hunk.OldStart + hunk.OldLines.Count;
        }

        result.AddRange(old[at..]);
        Assert.Equal(@new, result);
    }

    private sealed class LineHunkComparer : IEqualityComparer<LineHunk>
    {
        public static readonly LineHunkComparer Instance = new();

        public bool Equals(LineHunk? x, LineHunk? y) =>
            x is not null && y is not null && x.OldStart == y.OldStart && x.NewStart == y.NewStart &&
            x.OldLines.SequenceEqual(y.OldLines) && x.NewLines.SequenceEqual(y.NewLines);

        public int GetHashCode(LineHunk obj) => HashCode.Combine(obj.OldStart, obj.NewStart);
    }

    // DECISIONS P2-29 (g): past the edit distance limit there is no diff.
    [Fact]
    public void AnEditDistanceOverTheLimit_GivesNoHunks()
    {
        Assert.Null(MyersLineDiff.Hunks(["a", "b", "c"], ["x", "y", "c"], maxEditDistance: 3));
    }

    [Fact]
    public void AnEditDistanceAtTheLimit_IsDiffed()
    {
        var hunk = Assert.Single(MyersLineDiff.Hunks(["a", "b", "c"], ["x", "y", "c"], maxEditDistance: 4)!);

        Assert.Equal(["x", "y"], hunk.NewLines);
    }

    [Fact]
    public void ALargeRewriteNearTheLimit_IsDiffedCorrectly()
    {
        var old = Enumerable.Range(0, 3000).Select(i => $"line{i}").ToArray();
        var @new = old.Select((line, i) => i % 3 == 0 ? $"changed{i}" : line).ToArray();

        var hunks = MyersLineDiff.Hunks(old, @new, maxEditDistance: 2000)!;

        Assert.Equal(1000, hunks.Count);
        Assert.All(hunks, hunk => Assert.Equal([$"changed{hunk.OldStart}"], hunk.NewLines));
    }

    private static IReadOnlyList<LineHunk> Diff(IReadOnlyList<string> oldLines, IReadOnlyList<string> newLines) =>
        MyersLineDiff.Hunks(oldLines, newLines, int.MaxValue)!;
}
