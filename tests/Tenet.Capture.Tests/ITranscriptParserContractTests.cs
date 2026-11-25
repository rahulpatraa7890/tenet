using System.Text;
using Tenet.Core.Capture;
using Tenet.Core.Domain;

namespace Tenet.Capture.Tests;

/// <summary>
/// The behaviour every <see cref="ITranscriptParser"/> must have (R-SOLID-L, R-TEST-3; SPEC.md §7.1 steps 4 and 5).
/// Each parser's test class derives from this one and supplies sample lines in its own format.
/// </summary>
public abstract class ITranscriptParserContractTests
{
    /// <summary>Lines that are not a JSON object, so no line-based JSON format can use them; each is skipped with a warning.</summary>
    public static TheoryData<string> CorruptLines =>
    [
        "{\"type\":\"user\",\"message\":",
        "not json at all",
        "[1,2,3]",
        "null",
        "42",
        "\"a string\"",
        "\u0001\u0002\u0003",
    ];

    /// <summary>The tool whose format the parser reads.</summary>
    protected abstract AiTool ExpectedTool { get; }

    /// <summary>A complete line (no line ending) that yields at least one event.</summary>
    protected abstract string ValidLine { get; }

    /// <summary>Another complete line that yields at least one event, different from <see cref="ValidLine"/>.</summary>
    protected abstract string OtherValidLine { get; }

    /// <summary><see cref="ValidLine"/> with fields added that the format does not have today.</summary>
    protected abstract string ValidLineWithUnknownFields { get; }

    /// <summary>A valid line of a kind the format does not have today.</summary>
    protected abstract string UnknownKindLine { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Creates the parser under test.</summary>
    protected abstract ITranscriptParser CreateParser();

    [Fact]
    public void Tool_IsTheToolWhoseFormatItReads() => Assert.Equal(ExpectedTool, CreateParser().Tool);

    [Fact]
    public async Task FR01_ParseFromZero_ReadsEveryCompleteLine_AndEndsAfterTheLast()
    {
        var text = ValidLine + "\n" + OtherValidLine + "\n";

        var result = await ParseAsync(text, 0);

        Assert.Equal(Utf8Length(text), result.NextOffset);
        Assert.Empty(result.Warnings);
        Assert.Equal(
            [.. (await ParseAsync(ValidLine + "\n", 0)).Events, .. (await ParseAsync(OtherValidLine + "\n", 0)).Events],
            result.Events);
    }

    [Fact]
    public async Task FR01_ParseFromAnOffset_ReadsOnlyTheLinesAfterIt()
    {
        var first = ValidLine + "\n";
        var text = first + OtherValidLine + "\n";

        var result = await ParseAsync(text, Utf8Length(first));

        Assert.Equal((await ParseAsync(OtherValidLine + "\n", 0)).Events, result.Events);
        Assert.Equal(Utf8Length(text), result.NextOffset);
    }

    [Fact]
    public async Task FR01_ParseAtTheEnd_ReadsNothing()
    {
        var text = ValidLine + "\n";

        var result = await ParseAsync(text, Utf8Length(text));

        Assert.Empty(result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(Utf8Length(text), result.NextOffset);
    }

    [Fact]
    public async Task FR01_EmptyTranscript_ReadsNothing()
    {
        var result = await ParseAsync(string.Empty, 0);

        Assert.Empty(result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(0, result.NextOffset);
    }

    [Fact]
    public async Task FR01_HalfWrittenLastLine_IsNotConsumed()
    {
        var first = ValidLine + "\n";
        var half = OtherValidLine[..(OtherValidLine.Length / 2)];

        var result = await ParseAsync(first + half, 0);

        Assert.Equal((await ParseAsync(first, 0)).Events, result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(Utf8Length(first), result.NextOffset);
    }

    // A complete line without its line ending is still being written: it waits, even when it is valid JSON.
    [Fact]
    public async Task FR01_LastLineWithoutLineEnding_WaitsForTheNextCall()
    {
        var result = await ParseAsync(ValidLine, 0);

        Assert.Empty(result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(0, result.NextOffset);
    }

    [Fact]
    public async Task FR01_HalfWrittenLine_IsReadOnceItIsComplete()
    {
        var first = ValidLine + "\n";
        var text = first + OtherValidLine + "\n";
        var partial = await ParseAsync(first + OtherValidLine[..10], 0);

        var rest = await ParseAsync(text, partial.NextOffset);

        Assert.Equal((await ParseAsync(text, 0)).Events, [.. partial.Events, .. rest.Events]);
        Assert.Equal(Utf8Length(text), rest.NextOffset);
    }

    // SPEC.md §10 FR-1/FR-2: reading in chunks yields exactly what one full read yields, wherever the chunks end.
    [Fact]
    public async Task FR01_ChunkedReads_AtEveryCutPoint_EqualOneFullRead()
    {
        var text = ValidLine + "\n" + OtherValidLine + "\n" + ValidLine + "\n";
        var bytes = Encoding.UTF8.GetBytes(text);
        var full = await ParseAsync(bytes, 0);

        for (var cut = 0; cut <= bytes.Length; cut++)
        {
            var first = await ParseAsync(bytes[..cut], 0);
            var second = await ParseAsync(bytes, first.NextOffset);

            Assert.Equal(full.Events, [.. first.Events, .. second.Events]);
            Assert.Equal(bytes.Length, second.NextOffset);
        }
    }

    [Fact]
    public async Task FR03_UnknownFields_AreIgnored()
    {
        var expected = await ParseAsync(ValidLine + "\n", 0);

        var result = await ParseAsync(ValidLineWithUnknownFields + "\n", 0);

        Assert.NotEmpty(result.Events);
        Assert.Equal(expected.Events, result.Events);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task FR03_UnknownLineKind_IsSkippedWithAWarning_AndParsingContinues()
    {
        var first = ValidLine + "\n";
        var unknown = UnknownKindLine + "\n";
        var text = first + unknown + OtherValidLine + "\n";

        var result = await ParseAsync(text, 0);

        Assert.Equal((await ParseAsync(first + OtherValidLine + "\n", 0)).Events, result.Events);
        Assert.Equal([new TranscriptWarning(Utf8Length(first), TranscriptWarningReason.UnknownLineKind)], result.Warnings);
        Assert.Equal(Utf8Length(text), result.NextOffset);
    }

    [Theory]
    [MemberData(nameof(CorruptLines))]
    public async Task FR03_CorruptLine_IsSkippedWithAWarning_AndParsingContinues(string corruptLine)
    {
        var first = ValidLine + "\n";
        var corrupt = corruptLine + "\n";
        var text = first + corrupt + OtherValidLine + "\n";

        var result = await ParseAsync(text, 0);

        Assert.Equal((await ParseAsync(first + OtherValidLine + "\n", 0)).Events, result.Events);
        Assert.Equal([new TranscriptWarning(Utf8Length(first), TranscriptWarningReason.MalformedLine)], result.Warnings);
        Assert.Equal(Utf8Length(text), result.NextOffset);
    }

    [Fact]
    public async Task FR03_InvalidUtf8_IsSkippedWithAWarning()
    {
        byte[] bytes = [.. Encoding.UTF8.GetBytes("{\"type\":\"user\",\"x\":\""), 0xFF, 0xFE, .. "\"}\n"u8];

        var result = await ParseAsync(bytes, 0);

        Assert.Empty(result.Events);
        Assert.Equal([new TranscriptWarning(0, TranscriptWarningReason.MalformedLine)], result.Warnings);
        Assert.Equal(bytes.Length, result.NextOffset);
    }

    [Fact]
    public async Task BlankLines_AreSkippedWithoutAWarning()
    {
        var text = "\n" + ValidLine + "\n\r\n   \n";

        var result = await ParseAsync(text, 0);

        Assert.Equal((await ParseAsync(ValidLine + "\n", 0)).Events, result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(Utf8Length(text), result.NextOffset);
    }

    [Fact]
    public async Task CrlfLineEndings_GiveTheSameEventsAsLf()
    {
        var lf = ValidLine + "\n" + OtherValidLine + "\n";
        var crlf = ValidLine + "\r\n" + OtherValidLine + "\r\n";

        var result = await ParseAsync(crlf, 0);

        Assert.Equal((await ParseAsync(lf, 0)).Events, result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(Utf8Length(crlf), result.NextOffset);
    }

    // A chunk that ends between \r and \n holds no complete line yet.
    [Fact]
    public async Task CrlfLine_CutBetweenReturnAndNewline_Waits()
    {
        var result = await ParseAsync(ValidLine + "\r", 0);

        Assert.Empty(result.Events);
        Assert.Equal(0, result.NextOffset);
    }

    // SPEC.md does not say what an offset past the end means (a truncated or replaced transcript); it must not throw.
    [Fact]
    public async Task OffsetBeyondTheEnd_ReadsNothing_AndDoesNotThrow()
    {
        var text = ValidLine + "\n";

        var result = await ParseAsync(text, Utf8Length(text) + 100);

        Assert.Empty(result.Events);
        Assert.Empty(result.Warnings);
    }

    private static long Utf8Length(string text) => Encoding.UTF8.GetByteCount(text);

    private Task<TranscriptParseResult> ParseAsync(string text, long offset) =>
        ParseAsync(Encoding.UTF8.GetBytes(text), offset);

    private async Task<TranscriptParseResult> ParseAsync(byte[] bytes, long offset)
    {
        await using var stream = new MemoryStream(bytes, writable: false);
        return await CreateParser().ParseAsync(stream, offset, Token);
    }
}
