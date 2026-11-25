using System.Text;
using Tenet.Capture.ClaudeCode;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using static VerifyXunit.Verifier;

namespace Tenet.Capture.Tests.ClaudeCode;

/// <summary>
/// Claude Code's own format (SPEC.md §3.2), checked against the real fixture and its hand-checked parse in
/// <c>tests/fixtures/claude-code/README.md</c>, and against small synthetic fixtures (R-TEST-5).
/// </summary>
public sealed class ClaudeCodeTranscriptParserTests
{
    private const string RealFixture = "var-to-let-correction.jsonl";
    private const string Model = "claude-haiku-5-5";
    private const string SumFile = @"C:\work\demo\src\sum.ts";
    private const string Timestamp = "\"timestamp\":\"2026-11-25T10:00:00.000Z\"";

    /// <summary>Lines in Claude Code's shape whose fields have the wrong type or are missing.</summary>
    public static TheoryData<string> WrongShapeLines =>
    [
        "{}",
        "{\"type\":5}",
        "{\"type\":null}",
        "{\"type\":\"user\",\"message\":\"not an object\"," + Timestamp + "}",
        "{\"type\":\"user\",\"message\":{\"content\":\"no timestamp\"}}",
        "{\"type\":\"user\",\"message\":{\"content\":\"bad timestamp\"},\"timestamp\":\"yesterday\"}",
        "{\"type\":\"user\",\"message\":{\"content\":\"timestamp of the wrong type\"},\"timestamp\":17}",
        "{\"type\":\"user\",\"message\":{\"content\":42}," + Timestamp + "}",
        "{\"type\":\"user\"," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":\"not an array\"}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"model\":5,\"content\":[]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":3}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"input\":{}}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Read\"}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Write\",\"input\":{\"content\":\"no path\"}}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Write\",\"input\":{\"file_path\":\"a.ts\"}}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Edit\",\"input\":{\"file_path\":7,\"old_string\":\"a\",\"new_string\":\"b\"}}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Edit\",\"input\":{\"file_path\":\"a.ts\",\"new_string\":\"b\"}}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[\"not a block\"]}," + Timestamp + "}",
    ];

    /// <summary>Two cut points each, so the fixture is read in three chunks; they include cuts inside a line.</summary>
    public static TheoryData<int, int> ChunkCuts =>
    [
        (1, 2),
        (500, 12_000),
        (6_789, 6_790),
        (10_000, 20_000),
        (15_555, 31_111),
        (33_000, 33_001),
    ];

    /// <summary>The synthetic fixtures, each checked against its own snapshot.</summary>
    public static TheoryData<string> SyntheticFixtures =>
    [
        "format-drift.jsonl",
        "half-written-last-line.jsonl",
        "crlf-line-endings.jsonl",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR02_RealFixture_YieldsTheTwoAiEdits_WithFileModelAndContent()
    {
        var result = await ParseFixtureAsync(RealFixture);

        var edits = result.Events.OfType<AiEditEvent>().ToList();
        Assert.Equal(2, edits.Count);
        Assert.All(edits, edit =>
        {
            Assert.Equal(Model, edit.Model);
            Assert.Equal("Write", edit.ToolName);
            Assert.Equal(SumFile, edit.FilePath);
            Assert.Null(edit.ReplacedText);
        });
        Assert.Contains("var total = 0;", edits[0].WrittenText, StringComparison.Ordinal);
        Assert.Contains("let total = 0;", edits[1].WrittenText, StringComparison.Ordinal);
        Assert.Equal(DateTimeOffset.Parse("2026-11-25T10:24:02.390Z"), edits[0].Timestamp);
        Assert.Equal(DateTimeOffset.Parse("2026-11-25T10:24:29.418Z"), edits[1].Timestamp);
    }

    // Tool results arrive as "user" lines; they are not something the user wrote (fixture README, lines 35, 68, 74).
    [Fact]
    public async Task RealFixture_YieldsOnlyTheTwoMessagesTheUserTyped()
    {
        var result = await ParseFixtureAsync(RealFixture);

        var messages = result.Events.OfType<UserMessageEvent>().ToList();
        Assert.Equal(2, messages.Count);
        Assert.StartsWith("Create the file src/sum.ts", messages[0].Text, StringComparison.Ordinal);
        Assert.Equal(
            "No, don't use var in this project. We always use const or let, never var. Fix sum.ts.",
            messages[1].Text);
    }

    [Fact]
    public async Task RealFixture_TheReadToolCall_IsAToolCall_NotAnEdit()
    {
        var result = await ParseFixtureAsync(RealFixture);

        var call = Assert.Single(result.Events.OfType<ToolCallEvent>());
        Assert.Equal("Read", call.ToolName);
        Assert.Equal(Model, call.Model);
        Assert.Contains("sum.ts", call.InputJson, StringComparison.Ordinal);
    }

    // The 79 other lines are kinds Claude Code writes today; they are skipped without a warning.
    [Fact]
    public async Task RealFixture_IsReadToTheEnd_WithoutWarnings()
    {
        var bytes = await ReadFixtureAsync(RealFixture);

        var result = await ParseAsync(bytes, 0);

        Assert.Empty(result.Warnings);
        Assert.Equal(bytes.Length, result.NextOffset);
        Assert.Equal(
            [EventKind.UserMessage, EventKind.Edit, EventKind.AiMessage, EventKind.UserMessage, EventKind.ToolCall,
             EventKind.Edit, EventKind.AiMessage],
            result.Events.Select(e => e.Kind));
    }

    // Without byte offsets: this fixture predates the folder's eol=lf attribute, so older checkouts may hold CRLF.
    [Fact]
    public async Task RealFixture_MatchesTheSnapshot()
    {
        var result = await ParseFixtureAsync(RealFixture);

        await Verify(Snapshot.Of(result, withOffsets: false)).UseFileName(SnapshotName(RealFixture));
    }

    // SPEC.md §10 FR-1/FR-2: the fixture fed in three chunks yields the same events as one full read, no duplicates.
    [Theory]
    [MemberData(nameof(ChunkCuts))]
    public async Task FR01_RealFixtureInThreeChunks_EqualsOneFullRead(int firstCut, int secondCut)
    {
        var bytes = await ReadFixtureAsync(RealFixture);
        var full = await ParseAsync(bytes, 0);

        var first = await ParseAsync(bytes[..Math.Min(firstCut, bytes.Length)], 0);
        var second = await ParseAsync(bytes[..Math.Min(secondCut, bytes.Length)], first.NextOffset);
        var third = await ParseAsync(bytes, second.NextOffset);

        Assert.Equal(full.Events, [.. first.Events, .. second.Events, .. third.Events]);
        Assert.Equal(full.Warnings, [.. first.Warnings, .. second.Warnings, .. third.Warnings]);
        Assert.Equal(bytes.Length, third.NextOffset);
    }

    // SPEC.md §10 FR-3: unknown fields, an unknown event kind and one corrupt line; the rest is read, with warnings.
    [Fact]
    public async Task FR03_FormatDrift_IsReadWithTwoWarnings()
    {
        var bytes = await ReadFixtureAsync("format-drift.jsonl");

        var result = await ParseAsync(bytes, 0);

        Assert.Equal(
            [TranscriptWarningReason.UnknownLineKind, TranscriptWarningReason.MalformedLine],
            result.Warnings.Select(w => w.Reason));
        Assert.Equal([EventKind.UserMessage, EventKind.Edit, EventKind.AiMessage], result.Events.Select(e => e.Kind));
        Assert.Equal(bytes.Length, result.NextOffset);
    }

    [Theory]
    [MemberData(nameof(WrongShapeLines))]
    public async Task FR03_LineOfTheWrongShape_IsSkippedWithAWarning(string line)
    {
        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        Assert.Empty(result.Events);
        Assert.Equal([new TranscriptWarning(0, TranscriptWarningReason.MalformedLine)], result.Warnings);
    }

    [Theory]
    [MemberData(nameof(SyntheticFixtures))]
    public async Task SyntheticFixture_MatchesTheSnapshot(string fixture)
    {
        var result = await ParseFixtureAsync(fixture);

        await Verify(Snapshot.Of(result, withOffsets: true)).UseFileName(SnapshotName(fixture));
    }

    [Fact]
    public async Task EditTool_IsAnAiEdit_WithTheReplacedText()
    {
        const string line =
            """{"type":"assistant","message":{"model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"t","name":"Edit","input":{"file_path":"C:\\work\\demo\\src\\sum.ts","old_string":"var i","new_string":"let i","replace_all":true}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var edit = Assert.IsType<AiEditEvent>(Assert.Single(result.Events));
        Assert.Equal(new AiEditEvent(DateTimeOffset.Parse("2026-11-25T10:00:00Z"), Model, "Edit", SumFile, "var i", "let i"), edit);
    }

    // SPEC.md §7.9 step 3 reads the model from assistant lines; without one the model is unknown, never guessed.
    [Fact]
    public async Task AssistantLineWithoutModel_HasTheUnknownModel()
    {
        const string line =
            """{"type":"assistant","message":{"content":[{"type":"text","text":"Hello."}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var message = Assert.IsType<AiMessageEvent>(Assert.Single(result.Events));
        Assert.Equal(ModelName.Unknown, message.Model);
    }

    // A user line made of text blocks (Claude Code writes this when the prompt carries more than text) is typed text.
    [Fact]
    public async Task UserLineWithTextBlocks_IsAUserMessage()
    {
        const string line =
            """{"type":"user","message":{"content":[{"type":"text","text":"First."},{"type":"image","source":{}},{"type":"text","text":"Second."}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var message = Assert.IsType<UserMessageEvent>(Assert.Single(result.Events));
        Assert.Equal("First.\nSecond.", message.Text);
    }

    // Larger than the reader's buffer, so lines cross buffer boundaries.
    [Fact]
    public async Task TranscriptLargerThanTheReadBuffer_IsReadWhole()
    {
        var once = await ReadFixtureAsync(RealFixture);
        var fiveTimes = Enumerable.Repeat(once, 5).SelectMany(bytes => bytes).ToArray();
        var expected = (await ParseAsync(once, 0)).Events;

        var result = await ParseAsync(fiveTimes, 0);

        Assert.Equal(Enumerable.Repeat(expected, 5).SelectMany(events => events), result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(fiveTimes.Length, result.NextOffset);
    }

    [Fact]
    public async Task LineLongerThanTheReadBuffer_IsReadWhole()
    {
        var text = new string('x', 300_000);
        var line = "{\"type\":\"user\",\"message\":{\"content\":\"" + text + "\"}," + Timestamp + "}\n";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + line), 0);

        Assert.Equal(2, result.Events.Count);
        Assert.All(result.Events, e => Assert.Equal(text, Assert.IsType<UserMessageEvent>(e).Text));
    }

    [Fact]
    public async Task NegativeOffset_IsABug_AndThrows()
    {
        await using var stream = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => new ClaudeCodeTranscriptParser().ParseAsync(stream, -1, Token));
    }

    // Snapshots are named after their fixture: short enough for Windows paths, and easy to find.
    private static string SnapshotName(string fixture) => "ClaudeCode." + Path.GetFileNameWithoutExtension(fixture);

    private static string FixturePath(string name) =>
        Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "claude-code", name);

    private static Task<byte[]> ReadFixtureAsync(string name) => File.ReadAllBytesAsync(FixturePath(name), Token);

    private static async Task<TranscriptParseResult> ParseFixtureAsync(string name) =>
        await ParseAsync(await ReadFixtureAsync(name), 0);

    private static async Task<TranscriptParseResult> ParseAsync(byte[] bytes, long offset)
    {
        await using var stream = new MemoryStream(bytes, writable: false);
        return await new ClaudeCodeTranscriptParser().ParseAsync(stream, offset, Token);
    }
}
