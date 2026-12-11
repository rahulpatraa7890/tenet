using Tenet.Agent.Corrections.NoiseFilters;

namespace Tenet.Agent.Tests.Corrections.NoiseFilters;

/// <summary>
/// <c>AiAuthoredFilter</c>: the committed lines were written by another AI edit, not by the developer (SPEC.md §7.2;
/// DECISIONS P2-4, P2-28).
/// </summary>
public sealed class AiAuthoredFilterTests
{
    private readonly AiAuthoredFilter filter = new();

    [Fact]
    public void FR04_CommittedLinesWrittenByAnotherAiEdit_AreDropped()
    {
        var hunk = Hunks.Of(["old();"], ["first();", "second();"], otherAiWrittenTexts: ["before();\nfirst();\nsecond();\nafter();\n"]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void FR04_CommittedLinesNoAiEditWrote_AreKept()
    {
        var hunk = Hunks.Of(["old();"], ["human();"], otherAiWrittenTexts: ["first();\nsecond();"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void LinesThatAreNotAdjacentInTheAiText_AreKept()
    {
        var hunk = Hunks.Of(["old();"], ["first();", "second();"], otherAiWrittenTexts: ["first();\nmiddle();\nsecond();"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void LinesInAnotherOrder_AreKept()
    {
        var hunk = Hunks.Of(["old();"], ["second();", "first();"], otherAiWrittenTexts: ["first();\nsecond();"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void APartOfALine_DoesNotMatch()
    {
        var hunk = Hunks.Of(["old();"], ["first"], otherAiWrittenTexts: ["first();"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void AiTextWithCrlfOrLoneCrLineEndings_IsComparedAfterNormalisingToLf()
    {
        var hunk = Hunks.Of(["old();"], ["first();", "second();"], otherAiWrittenTexts: ["x();\r\nfirst();\rsecond();\r\n"]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void APureDeletion_IsNeverDropped()
    {
        var hunk = Hunks.Of(["old();"], [], otherAiWrittenTexts: ["anything();"]);

        Assert.False(filter.Drops(hunk));
    }

    // DECISIONS P2-28 (e): a run with no letter or digit is in almost every AI text, so it never counts as AI-authored.
    [Theory]
    [InlineData("")]
    [InlineData("}")]
    [InlineData("  );  ")]
    public void ACommittedRunWithNoLetterOrDigit_IsKept(string committedLine)
    {
        var hunk = Hunks.Of(["old();"], [committedLine], otherAiWrittenTexts: [$"a();\n\n{committedLine}\n}}\n  );  \n"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void ARunWithBlankLinesAndOneLineOfCode_IsMatched()
    {
        var hunk = Hunks.Of(["old();"], ["", "next();", "}"], otherAiWrittenTexts: ["a();\n\nnext();\n}\n"]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void NoOtherAiEdits_KeepTheHunk()
    {
        var hunk = Hunks.Of(["old();"], ["new();"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void AnyOneOfSeveralAiEdits_IsEnough()
    {
        var hunk = Hunks.Of(["old();"], ["new();"], otherAiWrittenTexts: ["unrelated();", "new();"]);

        Assert.True(filter.Drops(hunk));
    }
}
