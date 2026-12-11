using Tenet.Agent.Corrections;
using Tenet.Core.Domain;

namespace Tenet.Agent.Tests.Corrections;

/// <summary>The AI's final text of each edited region in a session (SPEC.md §7.2 step 1 and "Region"; DECISIONS P2-2, P2-7).</summary>
public sealed class FinalAiTextBuilderTests
{
    private const string FileA = "src/a.ts";
    private const string FileB = "src/b.ts";

    private readonly FinalAiTextBuilder builder = new();

    [Fact]
    public void NoEdits_GiveNoRegions()
    {
        Assert.Empty(builder.Build([]));
    }

    [Fact]
    public void OneEdit_IsOneRegion_WithItsWrittenText()
    {
        var edit = Edit(1, FileA, "old", "new line");

        var region = Assert.Single(builder.Build([edit]));

        Assert.Equal(FileA, region.File);
        Assert.Equal("new line", region.FinalText);
        Assert.Equal([edit.AiEdit], region.Chain);
    }

    [Fact]
    public void FR04_LaterEditInsideARegion_ReplacesThatOccurrence_AndJoinsTheRegionsChain()
    {
        var first = Edit(1, FileA, "x", "const a = 1;\nconst b = 2;\n");
        var second = Edit(2, FileA, "b = 2", "b = 3");

        var region = Assert.Single(builder.Build([first, second]));

        Assert.Equal("const a = 1;\nconst b = 3;\n", region.FinalText);
        Assert.Equal([first.AiEdit, second.AiEdit], region.Chain);
    }

    [Fact]
    public void EditWhoseReplacedTextIsInNoRegion_StartsANewRegion()
    {
        var first = Edit(1, FileA, "x", "alpha");
        var second = Edit(2, FileA, "beta", "gamma");

        var regions = builder.Build([first, second]);

        Assert.Equal(["alpha", "gamma"], regions.Select(r => r.FinalText));
        Assert.Equal([first.AiEdit], regions[0].Chain);
        Assert.Equal([second.AiEdit], regions[1].Chain);
    }

    [Fact]
    public void EditOfAnotherFile_NeverJoinsARegion()
    {
        var first = Edit(1, FileA, "x", "alpha");
        var second = Edit(2, FileB, "alpha", "beta");

        var regions = builder.Build([first, second]);

        Assert.Equal([(FileA, "alpha"), (FileB, "beta")], regions.Select(r => (r.File, r.FinalText)));
    }

    [Fact]
    public void FR04_WriteAfterEdits_ReplacesEveryEarlierRegionOfThatFile_Only()
    {
        var editA1 = Edit(1, FileA, "x", "one");
        var editB = Edit(2, FileB, "y", "other file");
        var editA2 = Edit(3, FileA, "z", "two");
        var write = Write(4, FileA, "whole file\n");

        var regions = builder.Build([editA1, editB, editA2, write]);

        Assert.Equal([(FileB, "other file"), (FileA, "whole file\n")], regions.Select(r => (r.File, r.FinalText)));
        Assert.Equal([write.AiEdit], regions[1].Chain);
    }

    [Fact]
    public void EditAfterWrite_UpdatesTheWholeFileRegion()
    {
        var write = Write(1, FileA, "line 1\nline 2\nline 3\n");
        var edit = Edit(2, FileA, "line 2", "line two");

        var region = Assert.Single(builder.Build([write, edit]));

        Assert.Equal("line 1\nline two\nline 3\n", region.FinalText);
        Assert.Equal([write.AiEdit, edit.AiEdit], region.Chain);
    }

    [Fact]
    public void Edits_AreTakenInTranscriptOrder_NotInTheOrderGiven()
    {
        var first = Edit(1, FileA, "x", "start");
        var second = Edit(2, FileA, "start", "end");

        var region = Assert.Single(builder.Build([second, first]));

        Assert.Equal("end", region.FinalText);
        Assert.Equal([first.AiEdit, second.AiEdit], region.Chain);
    }

    [Fact]
    public void Edits_InOneTranscriptLine_AreOrderedBySeq()
    {
        var first = Edit(1, FileA, "x", "start", seq: 0);
        var second = Edit(1, FileA, "start", "end", seq: 1);

        var region = Assert.Single(builder.Build([second, first]));

        Assert.Equal("end", region.FinalText);
    }

    [Fact]
    public void ReplacedTextThatOccursTwiceInARegion_ReplacesTheFirstOccurrence()
    {
        var first = Edit(1, FileA, "x", "a b a");
        var second = Edit(2, FileA, "a", "c");

        var region = Assert.Single(builder.Build([first, second]));

        Assert.Equal("c b a", region.FinalText);
    }

    // DECISIONS P2-2c: an Edit with replace_all changes every occurrence of its replaced text in the region it joins.
    [Fact]
    public void FR04_ReplaceAllEdit_ReplacesEveryOccurrenceInTheRegion()
    {
        var first = Edit(1, FileA, "x", "a b a");
        var second = Edit(2, FileA, "a", "c", replaceAll: true);

        var region = Assert.Single(builder.Build([first, second]));

        Assert.Equal("c b c", region.FinalText);
        Assert.Equal([first.AiEdit, second.AiEdit], region.Chain);
    }

    // PLAN T2.11 "Done when", proved at the region level (the detector, T2.4, is not built yet): the AI wrote a file,
    // then renamed a variable with replace_all, and the developer committed the file unchanged. The region's final text
    // equals the committed text, so no hunk can come from it; read as one replacement it would differ on two lines.
    [Fact]
    public void FR04_ReplaceAllEdit_FollowedByAnUnchangedCommit_GivesExactlyTheCommittedText()
    {
        const string committed = "let total = 0;\nfor (let i = 0; i < n; i++) {\n  total += i;\n}\nreturn total;\n";
        var write = Write(1, FileA, "let sum = 0;\nfor (let i = 0; i < n; i++) {\n  sum += i;\n}\nreturn sum;\n");
        var rename = Edit(2, FileA, "sum", "total", replaceAll: true);

        var region = Assert.Single(builder.Build([write, rename]));

        Assert.Equal(committed, region.FinalText);
    }

    // DECISIONS P2-2d: like Claude Code across the whole file, a replace_all edit changes every region of that file that
    // contains its replaced text, and is in the chain of each region it changed. Other files are not touched.
    [Fact]
    public void FR04_ReplaceAllEdit_ChangesEveryRegionOfTheFileThatContainsIt_AndJoinsEachChain()
    {
        var first = Edit(1, FileA, "x", "a one a");
        var other = Edit(2, FileB, "y", "a b");
        var second = Edit(3, FileA, "z", "a two a");
        var third = Edit(4, FileA, "q", "nothing");
        var all = Edit(5, FileA, "a", "c", replaceAll: true);

        var regions = builder.Build([first, other, second, third, all]);

        Assert.Equal(
            [(FileA, "c one c"), (FileB, "a b"), (FileA, "c two c"), (FileA, "nothing")],
            regions.Select(r => (r.File, r.FinalText)));
        Assert.Equal([first.AiEdit, all.AiEdit], regions[0].Chain);
        Assert.Equal([other.AiEdit], regions[1].Chain);
        Assert.Equal([second.AiEdit, all.AiEdit], regions[2].Chain);
        Assert.Equal([third.AiEdit], regions[3].Chain);
    }

    // DECISIONS P2-2d: the edit joins the most recently changed of the regions it changed; only that one becomes the
    // most recently changed region, so the next edit whose text both hold updates it.
    [Fact]
    public void ReplaceAllEdit_JoinsTheMostRecentlyChangedRegion_WhichTheNextEditUpdates()
    {
        var first = Edit(1, FileA, "x", "a one a");
        var second = Edit(2, FileA, "y", "a two a");
        var all = Edit(3, FileA, "a", "c", replaceAll: true);
        var next = Edit(4, FileA, "c", "d");

        var regions = builder.Build([first, second, all, next]);

        Assert.Equal(["c one c", "d two c"], regions.Select(r => r.FinalText));
    }

    [Fact]
    public void ReplaceAllEdit_WhoseWrittenTextContainsTheReplacedText_ReplacesEachOriginalOccurrenceOnce()
    {
        var first = Edit(1, FileA, "x", "a b a");
        var all = Edit(2, FileA, "a", "aa", replaceAll: true);

        var region = Assert.Single(builder.Build([first, all]));

        Assert.Equal("aa b aa", region.FinalText);
    }

    // Like Claude Code, overlapping occurrences are replaced left to right without overlap.
    [Fact]
    public void ReplaceAllEdit_WithOverlappingOccurrences_ReplacesLeftToRightWithoutOverlap()
    {
        var first = Edit(1, FileA, "x", "aaa");
        var all = Edit(2, FileA, "aa", "b", replaceAll: true);

        var region = Assert.Single(builder.Build([first, all]));

        Assert.Equal("ba", region.FinalText);
    }

    [Fact]
    public void ReplaceAllEdit_WhoseReplacedTextIsInNoRegion_StartsANewRegion()
    {
        var first = Edit(1, FileA, "x", "alpha");
        var all = Edit(2, FileA, "beta", "gamma", replaceAll: true);

        var regions = builder.Build([first, all]);

        Assert.Equal(["alpha", "gamma"], regions.Select(r => r.FinalText));
        Assert.Equal([all.AiEdit], regions[1].Chain);
    }

    [Fact]
    public void ReplacedTextInSeveralRegions_UpdatesTheMostRecentlyChangedRegion()
    {
        var first = Edit(1, FileA, "x", "return 1;");
        var second = Edit(2, FileA, "y", "return 2;");
        var third = Edit(3, FileA, "return 1;", "return 10;");
        var fourth = Edit(4, FileA, "return", "yield");

        var regions = builder.Build([first, second, third, fourth]);

        Assert.Equal(["yield 10;", "return 2;"], regions.Select(r => r.FinalText));
        Assert.Equal([first.AiEdit, third.AiEdit, fourth.AiEdit], regions[0].Chain);
    }

    [Fact]
    public void EditWithEmptyReplacedText_StartsANewRegion()
    {
        var first = Edit(1, FileA, "x", "alpha");
        var second = Edit(2, FileA, string.Empty, "beta");

        var regions = builder.Build([first, second]);

        Assert.Equal(["alpha", "beta"], regions.Select(r => r.FinalText));
    }

    [Fact]
    public void LineEndings_CrLfAndLoneCr_AreNormalisedToLf_BeforeMatchingAndInTheFinalText()
    {
        var write = Write(1, FileA, "line 1\r\nline 2\rline 3\r\n");
        var edit = Edit(2, FileA, "line 1\nline 2\n", "first\r\nsecond\n");

        var region = Assert.Single(builder.Build([write, edit]));

        Assert.Equal("first\nsecond\nline 3\n", region.FinalText);
    }

    [Fact]
    public void Regions_AreOrderedByTheirFirstEdit()
    {
        var first = Edit(1, FileB, "x", "b region");
        var second = Edit(2, FileA, "y", "a region");
        var third = Edit(3, FileB, "b region", "b changed");

        var regions = builder.Build([first, second, third]);

        Assert.Equal(["b changed", "a region"], regions.Select(r => r.FinalText));
    }

    private static RegionEdit Edit(
        long lineOffset, string file, string replaced, string written, int seq = 0, bool replaceAll = false) =>
        new(AiEditAt(lineOffset, seq, file, written), replaced, replaceAll);

    private static RegionEdit Write(long lineOffset, string file, string written) =>
        new(AiEditAt(lineOffset, 0, file, written), null, ReplaceAll: false);

    private static AiEdit AiEditAt(long lineOffset, int seq, string file, string written) =>
        new(
            lineOffset * 10 + seq,
            "0f8fad5b-d9cb-469f-a165-70867728950e",
            lineOffset,
            seq,
            "model-a",
            file,
            null,
            written,
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero),
            AiEditSource.Live);
}
