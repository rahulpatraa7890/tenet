using Tenet.Core.Git;

namespace Tenet.Core.Tests.Git;

// Edge cases of git's unified diff output that a temp repository cannot produce on every OS.
public sealed class UnifiedDiffParserTests
{
    [Fact]
    public void ContentLinesThatLookLikeFileHeaders_AreContentNotHeaders()
    {
        const string Diff =
            "diff --git a/q.sql b/q.sql\nindex 1..2 100644\n--- a/q.sql\n+++ b/q.sql\n" +
            "@@ -1,2 +1,2 @@\n--- old comment\n-x\n+++ new comment\n+y\n" +
            "@@ -9 +9,0 @@\n-gone\n";

        var hunks = UnifiedDiffParser.Parse(Diff);

        Assert.Equal([new DiffHunk("q.sql", 1, 2), new DiffHunk("q.sql", 9, 0)], hunks);
    }

    // git quotes a path with special characters C-style, with octal escapes for non-ASCII bytes.
    [Fact]
    public void QuotedPath_IsUnquoted()
    {
        const string Quoted = """
            "b/na\303\257ve \"q\"\tt\\x.txt"
            """;
        var diff = "diff --git a/x b/x\n--- " + Quoted.Replace("b/", "a/", StringComparison.Ordinal) + "\n+++ " + Quoted +
                   "\n@@ -0,0 +1 @@\n+x\n";

        var hunks = UnifiedDiffParser.Parse(diff);

        Assert.Equal([new DiffHunk("naïve \"q\"\tt\\x.txt", 1, 1)], hunks);
    }

    // git ends an unquoted path that contains a space with a tab.
    [Fact]
    public void PathWithSpace_LosesGitsTrailingTab()
    {
        const string Diff = "diff --git a/s p.txt b/s p.txt\n--- a/s p.txt\t\n+++ b/s p.txt\t\n@@ -1 +1 @@\n-a\n+b\n";

        Assert.Equal([new DiffHunk("s p.txt", 1, 1)], UnifiedDiffParser.Parse(Diff));
    }

    [Fact]
    public void DeletedFileAndNoNewlineMarker_GiveNoExtraHunk()
    {
        const string NoNewline = "\\ No newline at end of file\n";
        var diff =
            "diff --git a/d.txt b/d.txt\ndeleted file mode 100644\n--- a/d.txt\n+++ /dev/null\n@@ -1 +0,0 @@\n-a\n" +
            NoNewline +
            "diff --git a/e.txt b/e.txt\n--- a/e.txt\n+++ b/e.txt\n@@ -1 +1 @@\n-a\n" + NoNewline + "+b\n";

        Assert.Equal([new DiffHunk("e.txt", 1, 1)], UnifiedDiffParser.Parse(diff));
    }

    [Fact]
    public void BinaryFile_HasNoHunks()
    {
        const string Diff = "diff --git a/i.png b/i.png\nindex 1..2 100644\nBinary files a/i.png and b/i.png differ\n";

        Assert.Empty(UnifiedDiffParser.Parse(Diff));
    }
}
