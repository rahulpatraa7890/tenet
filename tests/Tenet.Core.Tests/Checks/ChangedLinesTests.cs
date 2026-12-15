using Tenet.Core.Checks;
using Tenet.Core.Git;

namespace Tenet.Core.Tests.Checks;

// SPEC.md §7.8 step 3 (DECISIONS W4-b): the changed lines of a git diff, with untracked new files wholly changed.
public sealed class ChangedLinesTests
{
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void FR10_ALine_IsChanged_OnlyInsideAHunk(int line, bool changed)
    {
        var lines = ChangedLines.FromDiff([new DiffHunk("src/a.ts", 5, 3)], ["src/a.ts"], [new GitIndexEntry("src/a.ts", false)]);

        Assert.Equal(changed, lines.Contains("src/a.ts", line));
    }

    [Fact]
    public void FR10_ARemovalOnlyHunk_CoversNoLine()
    {
        var lines = ChangedLines.FromDiff([new DiffHunk("src/a.ts", 5, 0)], ["src/a.ts"], [new GitIndexEntry("src/a.ts", false)]);

        Assert.False(lines.Contains("src/a.ts", 5));
        Assert.False(lines.Contains("src/a.ts", 6));
    }

    [Fact]
    public void FR10_ATrackedFileWithNoHunk_HasNoChangedLine()
    {
        var lines = ChangedLines.FromDiff([], ["src/a.ts"], [new GitIndexEntry("src/a.ts", false)]);

        Assert.False(lines.Contains("src/a.ts", 1));
    }

    [Fact]
    public void FR10_AnUntrackedTargetFileWithNoHunk_IsWhollyChanged()
    {
        var lines = ChangedLines.FromDiff([], ["src/new.ts"], [new GitIndexEntry("src/a.ts", false)]);

        Assert.True(lines.Contains("src/new.ts", 1));
        Assert.True(lines.Contains("src/new.ts", 900));
    }

    [Fact]
    public void FR10_AFileThatIsNotATarget_IsNotWhollyChanged()
    {
        var lines = ChangedLines.FromDiff([], ["src/new.ts"], []);

        Assert.False(lines.Contains("src/other.ts", 1));
    }

    [Fact]
    public void FR10_AFileWithAHunk_IsNotWhollyChanged_EvenWhenUntracked()
    {
        var lines = ChangedLines.FromDiff([new DiffHunk("src/a.ts", 2, 1)], ["src/a.ts"], []);

        Assert.True(lines.Contains("src/a.ts", 2));
        Assert.False(lines.Contains("src/a.ts", 3));
    }

    [Fact]
    public void FR10_Paths_AreComparedExactly()
    {
        var lines = ChangedLines.FromDiff([new DiffHunk("src/A.ts", 1, 1)], ["src/A.ts"], [new GitIndexEntry("src/A.ts", false)]);

        Assert.False(lines.Contains("src/a.ts", 1));
    }

    [Fact]
    public void FR10_HunksOfOneFile_AreAllUsed()
    {
        var lines = ChangedLines.FromDiff(
            [new DiffHunk("src/a.ts", 1, 1), new DiffHunk("src/a.ts", 10, 2)], ["src/a.ts"], [new GitIndexEntry("src/a.ts", false)]);

        Assert.True(lines.Contains("src/a.ts", 1));
        Assert.True(lines.Contains("src/a.ts", 11));
        Assert.False(lines.Contains("src/a.ts", 5));
    }

    // SPEC.md §7.8 step 3, hooks (DECISIONS W4-d T4.6 (1)): the changed lines of one edit are the lines it wrote, in that
    // file only.
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public void FR10_AnEdit_ChangesOnlyTheLinesItWrote(int line, bool changed)
    {
        var lines = ChangedLines.OfEdit("src/a.ts", [3, 4]);

        Assert.Equal(changed, lines.Contains("src/a.ts", line));
        Assert.False(lines.Contains("src/b.ts", 3));
    }

    // A Write that creates a file wrote all of it (DECISIONS W4-d T4.6 (1)).
    [Theory]
    [InlineData(1)]
    [InlineData(10_000)]
    public void FR10_AWholeFileEdit_ChangesEveryLineOfThatFileOnly(int line)
    {
        var lines = ChangedLines.OfWholeFile("src/a.ts");

        Assert.True(lines.Contains("src/a.ts", line));
        Assert.False(lines.Contains("src/b.ts", line));
    }
}
