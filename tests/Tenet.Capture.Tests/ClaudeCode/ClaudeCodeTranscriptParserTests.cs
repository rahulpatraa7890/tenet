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
        "{\"type\":\"user\",\"message\":{\"content\":[\"not a block\"]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Read\",\"input\":\"not an object\"}]}," + Timestamp + "}",
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Write\",\"input\":[1]}]}," + Timestamp + "}",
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
        "todo-write.jsonl",
    ];

    /// <summary>
    /// Valid lines with <c>@@</c> inside a string the parser reads, and which corruptions to put there: invalid UTF-8
    /// bytes, a lone surrogate escape, or both. The raw tool input is kept as JSON text, so a lone surrogate escape
    /// there is valid text, not a corruption.
    /// </summary>
    public static TheoryData<string, string> CorruptedReadStrings =>
    [
        ("""{"type":"user@@","message":{"content":"Hi"},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"user","message":{"content":"Hi"},"timestamp":"2026-11-25T10:00:00.000Z@@"}""", Both),
        ("""{"type":"user","message":{"content":"Hi@@"},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"user","message":{"content":[{"type":"text","text":"Hi@@"}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"assistant","message":{"model":"claude-haiku-5-5@@","content":[{"type":"text","text":"Hi"}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"assistant","message":{"model":"m","content":[{"type":"text","text":"Hi@@"}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","name":"Read@@","input":{"file_path":"a.ts"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","name":"Read","input":{"file_path":"a.ts@@"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", InvalidUtf8),
        ("""{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","name":"Write","input":{"file_path":"a.ts@@","content":"x"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","name":"Write","input":{"file_path":"a.ts","content":"x@@"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","name":"Edit","input":{"file_path":"a.ts","old_string":"a@@","new_string":"b"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
        ("""{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","name":"Edit","input":{"file_path":"a.ts","old_string":"a","new_string":"b@@"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""", Both),
    ];

    private const string InvalidUtf8 = "invalid UTF-8";
    private const string Both = "invalid UTF-8 and lone surrogate";

    private const string NextLine =
        """{"type":"user","message":{"content":"Next."},"timestamp":"2026-11-25T10:00:01.000Z"}""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Review of T1.7: JsonDocument accepts these lines, but reading the string throws; that must not stop capture.
    [Theory]
    [MemberData(nameof(CorruptedReadStrings))]
    public async Task FR03_CorruptStringThatIsRead_SkipsTheLineWithAWarning_AndTheNextLineIsRead(string template, string corruptions)
    {
        List<byte[]> corruptionBytes = corruptions == Both ? [[0xFF, 0xFE], "\\ud800"u8.ToArray()] : [[0xFF, 0xFE]];
        var parts = template.Split("@@");
        var expected = (await ParseAsync(Encoding.UTF8.GetBytes(NextLine + "\n"), 0)).Events;

        foreach (var bad in corruptionBytes)
        {
            byte[] bytes =
            [
                .. Encoding.UTF8.GetBytes(parts[0]), .. bad, .. Encoding.UTF8.GetBytes(parts[1] + "\n" + NextLine + "\n"),
            ];

            var result = await ParseAsync(bytes, 0);

            Assert.Equal([new TranscriptWarning(0, TranscriptWarningReason.MalformedLine)], result.Warnings);
            Assert.Equal(expected, result.Events);
            Assert.Equal(bytes.Length, result.NextOffset);
        }
    }

    [Fact]
    public void MaxLineBytes_Is64MiB() => Assert.Equal(64 * 1024 * 1024, ClaudeCodeTranscriptParser.MaxLineBytes);

    [Fact]
    public void MaxBytesPerCall_Is64MiB() => Assert.Equal(64 * 1024 * 1024, ClaudeCodeTranscriptParser.MaxBytesPerCall);

    // SPEC.md §7.1 step 4 (owner decision 2026-12-08): one call stops after the complete line that reaches the per-call
    // limit, says so, and the next call goes on from there.
    [Fact]
    public async Task FR01_OneCall_StopsAfterTheLineThatReachesTheLimit_AndTheNextCallContinues()
    {
        var line = Encoding.UTF8.GetBytes(NextLine + "\n");
        var bytes = line.Concat(line).Concat(line).ToArray();
        var parser = new ClaudeCodeTranscriptParser(ClaudeCodeTranscriptParser.MaxLineBytes, maxBytesPerCall: line.Length + 1);
        await using var stream = new MemoryStream(bytes, writable: false);

        var first = await parser.ParseAsync(stream, 0, Token);
        var second = await parser.ParseAsync(stream, first.NextOffset, Token);

        Assert.Equal(2 * line.Length, first.NextOffset);
        Assert.True(first.ReachedLimit);
        Assert.Equal(2, first.Lines.Count);
        Assert.Equal(bytes.Length, second.NextOffset);
        Assert.False(second.ReachedLimit);
        Assert.Single(second.Lines);
    }

    // "Reaches" includes "ends exactly at": a line ending at the limit stops the call.
    [Fact]
    public async Task FR01_ALineEndingExactlyAtTheLimit_StopsTheCall()
    {
        var line = Encoding.UTF8.GetBytes(NextLine + "\n");
        var parser = new ClaudeCodeTranscriptParser(ClaudeCodeTranscriptParser.MaxLineBytes, maxBytesPerCall: line.Length);
        await using var stream = new MemoryStream([.. line, .. line], writable: false);

        var result = await parser.ParseAsync(stream, 0, Token);

        Assert.Equal(line.Length, result.NextOffset);
        Assert.True(result.ReachedLimit);
    }

    // A line over the per-line limit still counts towards the per-call limit, though its bytes are never kept.
    [Fact]
    public async Task FR01_ASkippedLongLine_CountsTowardsThePerCallLimit()
    {
        var longLine = Encoding.UTF8.GetBytes(new string('x', 300) + "\n");
        var line = Encoding.UTF8.GetBytes(NextLine + "\n");
        var parser = new ClaudeCodeTranscriptParser(maxLineBytes: 100, maxBytesPerCall: 200);
        await using var stream = new MemoryStream([.. longLine, .. line], writable: false);

        var result = await parser.ParseAsync(stream, 0, Token);

        Assert.Equal(longLine.Length, result.NextOffset);
        Assert.True(result.ReachedLimit);
        Assert.Single(result.Warnings);
    }

    // Review of T1.7: a line longer than the cap is skipped with a warning once it is complete; reading goes on after it.
    [Fact]
    public async Task FR03_LineLongerThanTheCap_IsSkippedWithAWarning_AndTheNextLineIsRead()
    {
        var longLine = "{\"type\":\"user\",\"message\":{\"content\":\"" + new string('x', 200) + "\"}," + Timestamp + "}\n";
        var bytes = Encoding.UTF8.GetBytes(longLine + NextLine + "\n");
        var parser = new ClaudeCodeTranscriptParser(maxLineBytes: 100);
        await using var stream = new MemoryStream(bytes, writable: false);

        var result = await parser.ParseAsync(stream, 0, Token);

        Assert.Equal([new TranscriptWarning(0, TranscriptWarningReason.MalformedLine)], result.Warnings);
        Assert.Equal((await ParseAsync(Encoding.UTF8.GetBytes(NextLine + "\n"), 0)).Events, result.Events);
        Assert.Equal(bytes.Length, result.NextOffset);
    }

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

    /// <summary>
    /// User lines that the human did not type (SPEC.md §3.2, decision P10): a slash-command expansion or injected
    /// note (<c>isMeta</c>), and a sub-agent's prompt from its parent agent (<c>isSidechain</c>).
    /// </summary>
    public static TheoryData<string> UserLinesNotTypedByTheUser =>
    [
        """{"type":"user","isMeta":true,"message":{"role":"user","content":"Caveat: the messages below were generated by the user while running local commands."},"timestamp":"2026-11-25T10:00:00.000Z"}""",
        """{"type":"user","isMeta":true,"message":{"role":"user","content":[{"type":"text","text":"Expanded slash command text."}]},"timestamp":"2026-11-25T10:00:00.000Z"}""",
        """{"type":"user","isSidechain":true,"message":{"role":"user","content":"Find every file that declares a variable with var."},"timestamp":"2026-11-25T10:00:00.000Z"}""",
    ];

    [Theory]
    [MemberData(nameof(UserLinesNotTypedByTheUser))]
    public async Task FR01_UserLineNotTypedByTheUser_IsSkippedQuietly(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n" + NextLine + "\n");

        var result = await ParseAsync(bytes, 0);

        Assert.Equal((await ParseAsync(Encoding.UTF8.GetBytes(NextLine + "\n"), 0)).Events, result.Events);
        Assert.Empty(result.Warnings);
        Assert.Equal(bytes.Length, result.NextOffset);
    }

    /// <summary>The flags are booleans; any value other than a JSON <c>true</c> leaves the line a user message.</summary>
    public static TheoryData<string> UserLinesWithAFlagThatIsNotTrue =>
    [
        """{"type":"user","isMeta":"true","message":{"content":"Typed."},"timestamp":"2026-11-25T10:00:00.000Z"}""",
        """{"type":"user","isMeta":1,"message":{"content":"Typed."},"timestamp":"2026-11-25T10:00:00.000Z"}""",
        """{"type":"user","isSidechain":"true","message":{"content":"Typed."},"timestamp":"2026-11-25T10:00:00.000Z"}""",
        """{"type":"user","isMeta":null,"message":{"content":"Typed."},"timestamp":"2026-11-25T10:00:00.000Z"}""",
    ];

    [Theory]
    [MemberData(nameof(UserLinesWithAFlagThatIsNotTrue))]
    public async Task FR01_UserLineWithAFlagThatIsNotTrue_IsAUserMessage(string line)
    {
        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var message = Assert.IsType<UserMessageEvent>(Assert.Single(result.Events));
        Assert.Equal("Typed.", message.Text);
        Assert.Empty(result.Warnings);
    }

    /// <summary>Meta and sub-agent user lines whose needed fields are missing or of the wrong type.</summary>
    public static TheoryData<string> MalformedUserLinesNotTypedByTheUser =>
    [
        """{"type":"user","isMeta":true,"message":{"content":42},"timestamp":"2026-11-25T10:00:00.000Z"}""",
        """{"type":"user","isSidechain":true,"message":{"content":"No timestamp."}}""",
    ];

    // FR-3: skipping a line the user did not type must not hide that the line is malformed.
    [Theory]
    [MemberData(nameof(MalformedUserLinesNotTypedByTheUser))]
    public async Task FR03_MalformedUserLineNotTypedByTheUser_IsSkippedWithAWarning(string line)
    {
        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        Assert.Empty(result.Events);
        Assert.Equal([new TranscriptWarning(0, TranscriptWarningReason.MalformedLine)], result.Warnings);
    }

    // P10: a sub-agent's edits change the user's files, so they are AI edits like the main agent's.
    [Fact]
    public async Task FR02_SidechainAssistantEdit_IsAnAiEdit()
    {
        const string line =
            """{"type":"assistant","isSidechain":true,"agentId":"a1","message":{"model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"t","name":"Write","input":{"file_path":"C:\\work\\demo\\src\\sum.ts","content":"let total = 0;\n"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var edit = Assert.IsType<AiEditEvent>(Assert.Single(result.Events));
        Assert.Equal(new AiEditEvent(DateTimeOffset.Parse("2026-11-25T10:00:00Z"), Model, "Write", SumFile, null, "let total = 0;\n"), edit);
    }

    // P10: notebooks are not checked in v1, so a NotebookEdit is recorded as a tool call, not an AI edit.
    [Fact]
    public async Task FR02_NotebookEdit_IsAToolCall_NotAnAiEdit()
    {
        const string line =
            """{"type":"assistant","message":{"model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"t","name":"NotebookEdit","input":{"notebook_path":"C:\\work\\demo\\a.ipynb","cell_id":"c1","new_source":"x = 1"}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var call = Assert.IsType<ToolCallEvent>(Assert.Single(result.Events));
        Assert.Equal("NotebookEdit", call.ToolName);
        Assert.Contains("new_source", call.InputJson, StringComparison.Ordinal);
    }

    // P10: an Edit with replace_all may change several places, but it is one tool call and so one AI edit. DECISIONS
    // P2-2c: the edit keeps the flag, so the region model can replace every occurrence.
    [Fact]
    public async Task FR02_EditWithReplaceAll_IsOneAiEdit_WithTheReplacedText_AndTheFlag()
    {
        const string line =
            """{"type":"assistant","message":{"model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"t","name":"Edit","input":{"file_path":"C:\\work\\demo\\src\\sum.ts","old_string":"var i","new_string":"let i","replace_all":true}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var edit = Assert.IsType<AiEditEvent>(Assert.Single(result.Events));
        Assert.Equal(
            new AiEditEvent(DateTimeOffset.Parse("2026-11-25T10:00:00Z"), Model, "Edit", SumFile, "var i", "let i", ReplaceAll: true),
            edit);
    }

    // DECISIONS P2-2c: only a JSON true sets the flag; false, a missing flag or any other value is read as false.
    [Theory]
    [InlineData(",\"replace_all\":false")]
    [InlineData("")]
    [InlineData(",\"replace_all\":\"true\"")]
    [InlineData(",\"replace_all\":1")]
    [InlineData(",\"replace_all\":null")]
    public async Task FR02_EditWithoutAJsonTrueReplaceAll_IsNotReplaceAll(string flag)
    {
        var line =
            """{"type":"assistant","message":{"model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"t","name":"Edit","input":{"file_path":"C:\\work\\demo\\src\\sum.ts","old_string":"var i","new_string":"let i"""
            + "\""
            + flag
            + """}}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        var edit = Assert.IsType<AiEditEvent>(Assert.Single(result.Events));
        Assert.Equal(("var i", "let i", false), (edit.ReplacedText, edit.WrittenText, edit.ReplaceAll));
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

    [Fact]
    public async Task FR13_RealFixture_NamesTheModelOfItsAssistantLines()
    {
        var result = await ParseFixtureAsync(RealFixture);

        Assert.Equal(Model, result.NewestMainThreadModel);
    }

    [Fact]
    public async Task FR13_TranscriptWithoutAssistantLines_NamesNoModel()
    {
        var result = await ParseAsync(Encoding.UTF8.GetBytes(NextLine + "\n"), 0);

        Assert.Null(result.NewestMainThreadModel);
    }

    // SPEC.md §7.9 step 3: the newest main-thread assistant line with a model names the model. The first line is
    // always a main-thread line with model "first"; the second line is the one under test.
    public static TheoryData<string, string> SecondAssistantLines =>
    [
        ("""{"type":"assistant","message":{"model":"second","content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "second"),
        ("""{"type":"assistant","isSidechain":false,"message":{"model":"second","content":[]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "second"),
        ("""{"type":"assistant","message":{"model":"second","content":[{"type":"thinking","thinking":"x"}]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "second"),
        ("""{"type":"assistant","isSidechain":true,"message":{"model":"sub-agent","content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "first"),
        ("""{"type":"assistant","message":{"content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "first"),
        ("""{"type":"assistant","message":{"model":null,"content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "first"),
        ("""{"type":"assistant","message":{"model":" ","content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "first"),
        ("""{"type":"assistant","message":{"model":"malformed","content":"not an array"},"timestamp":"2026-11-25T10:00:01.000Z"}""", "first"),
        ("""{"type":"user","message":{"model":"user-line","content":"Hi."},"timestamp":"2026-11-25T10:00:01.000Z"}""", "first"),
        ("""{"type":"assistant","message":{"model":"<synthetic>","content":[{"type":"text","text":"API Error: 529 overloaded."}]},"timestamp":"2026-11-25T10:00:01.000Z"}""", "first"),
    ];

    // SPEC.md §7.9 step 3 counts only lines ingested in this call: a parse from an offset does not see earlier lines.
    [Fact]
    public async Task FR13_ParseFromAnOffsetAfterTheAssistantLine_NamesNoModel()
    {
        const string assistantLine =
            """{"type":"assistant","message":{"model":"first","content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";
        var bytes = Encoding.UTF8.GetBytes(assistantLine + "\n" + NextLine + "\n");

        var result = await ParseAsync(bytes, Encoding.UTF8.GetByteCount(assistantLine + "\n"));

        Assert.Null(result.NewestMainThreadModel);
    }

    // A half-written last line is left for the next call (SPEC.md §7.1 step 4), so its model is not ingested yet. The
    // last line here is whole JSON without its line ending, so only the "complete lines only" rule keeps it out.
    [Fact]
    public async Task FR13_HalfWrittenLastAssistantLine_DoesNotNameItsModel()
    {
        const string firstLine =
            """{"type":"assistant","message":{"model":"first","content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";
        const string halfLine =
            """{"type":"assistant","message":{"model":"second","content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:01.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(firstLine + "\n" + halfLine), 0);

        Assert.Equal("first", result.NewestMainThreadModel);
    }

    [Theory]
    [MemberData(nameof(SecondAssistantLines))]
    public async Task FR13_NewestMainThreadModel_SkipsSubAgentLinesAndLinesWithoutAModel(string secondLine, string expected)
    {
        const string firstLine =
            """{"type":"assistant","message":{"model":"first","content":[{"type":"text","text":"Hi."}]},"timestamp":"2026-11-25T10:00:00.000Z"}""";

        var result = await ParseAsync(Encoding.UTF8.GetBytes(firstLine + "\n" + secondLine + "\n"), 0);

        Assert.Equal(expected, result.NewestMainThreadModel);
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
