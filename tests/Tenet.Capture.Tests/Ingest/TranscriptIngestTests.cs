using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tenet.Capture.ClaudeCode;
using Tenet.Capture.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using static Tenet.Capture.Tests.Ingest.TranscriptLines;

namespace Tenet.Capture.Tests.Ingest;

// The ingest pipeline, parse → redact → store (R-PAT-6; SPEC.md §7.1 steps 3 to 7; FR-1, FR-2, FR-3, FR-15), against a
// real temp-file database and transcript.
public sealed class TranscriptIngestTests : IAsyncLifetime
{
    private const string RealFixture = "var-to-let-correction.jsonl";

    private IngestWorkspace workspace = null!;

    private static CancellationToken Token => IngestWorkspace.Token;

    public async ValueTask InitializeAsync() => workspace = await IngestWorkspace.CreateAsync();

    public ValueTask DisposeAsync()
    {
        workspace.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR01_FR02_RealFixture_StoresItsEventsAndAiEdits_AndTheOffsetOfItsEnd()
    {
        var bytes = await ReadFixtureAsync(RealFixture, workspace.RepoRoot);
        await workspace.WriteTranscriptAsync(bytes);

        var outcome = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.Stored, outcome.Value);
        Assert.Equal(bytes.Length, await workspace.ReadOffsetAsync());
        Assert.Equal(
            [EventKind.UserMessage, EventKind.Edit, EventKind.AiMessage, EventKind.UserMessage, EventKind.ToolCall,
             EventKind.Edit, EventKind.AiMessage],
            (await workspace.EventsAsync()).Select(e => e.Kind));
        var edits = await workspace.AiEditsAsync();
        Assert.Equal(2, edits.Count);
        Assert.All(edits, edit =>
        {
            Assert.Equal(Model, edit.Model);
            Assert.Equal(AiEditSource.Live, edit.Source);
            Assert.Null(edit.BeforeHash);
        });
        Assert.Contains("let total = 0;", edits[1].AfterText, StringComparison.Ordinal);
        Assert.Empty(workspace.Log.Warnings);
    }

    // SPEC.md §10 FR-1/FR-2: a transcript fed in three chunks yields the same events and AI edits as one full read, with
    // no duplicates. The cuts fall inside lines, so each call also meets a half-written last line.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(500, 12_000)]
    [InlineData(6_789, 6_790)]
    [InlineData(15_555, 31_111)]
    public async Task FR01_FR02_TranscriptFedInThreeChunks_StoresWhatOneFullReadStores(int firstCut, int secondCut)
    {
        var bytes = await ReadFixtureAsync(RealFixture, workspace.RepoRoot);
        using var full = await IngestWorkspace.CreateAsync();
        await full.WriteTranscriptAsync(bytes);
        Assert.True((await full.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token)).IsSuccess);

        await workspace.WriteTranscriptAsync(bytes[..firstCut]);
        Assert.True((await workspace.IngestAsync()).IsSuccess);
        await workspace.AppendTranscriptAsync(bytes[firstCut..secondCut]);
        Assert.True((await workspace.IngestAsync()).IsSuccess);
        await workspace.AppendTranscriptAsync(bytes[secondCut..]);
        Assert.True((await workspace.IngestAsync()).IsSuccess);

        Assert.Equal(EventRows(await full.EventsAsync()), EventRows(await workspace.EventsAsync()));
        Assert.Equal(EditRows(await full.AiEditsAsync()), EditRows(await workspace.AiEditsAsync()));
        Assert.Equal(bytes.Length, await workspace.ReadOffsetAsync());
    }

    [Fact]
    public async Task FR01_IngestAgain_WithNoNewLines_StoresNothing()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var.")));
        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var again = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.NothingNew, again.Value);
        Assert.Single(await workspace.EventsAsync());
    }

    // SPEC.md §7.9 step 3 (T1.13): the hook resolves the session's model from the main-thread AI lines it ingested.
    [Fact]
    public async Task FR13_StoredLines_ReportTheNewestMainThreadModel()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var."), Edit(Path.Combine(workspace.RepoRoot, "a.ts"), "var a;", "let a;", 1)));

        var report = await workspace.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token);

        Assert.Equal(new IngestReport(IngestOutcome.Stored, Model), report.Value);
    }

    // Lines read in an earlier call do not name the model again: an ingest that stores nothing reports no model.
    [Fact]
    public async Task FR13_NothingNew_ReportsNoModel()
    {
        await workspace.WriteTranscriptAsync(Bytes(Edit(Path.Combine(workspace.RepoRoot, "a.ts"), "var a;", "let a;")));
        await workspace.IngestAsync();

        var again = await workspace.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token);

        Assert.Equal(new IngestReport(IngestOutcome.NothingNew, null), again.Value);
    }

    // SPEC.md §7.1 step 3: the transcript may lag behind the conversation; a half-written last line waits.
    [Fact]
    public async Task FR01_LaggingTranscript_HalfWrittenLastLine_WaitsForTheNextCall_WithoutAnError()
    {
        var first = User("Never use var.");
        var second = User("Use const.", 1);
        await workspace.WriteTranscriptAsync(Bytes(first, second[..20]));

        var lagging = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.Stored, lagging.Value);
        Assert.Single(await workspace.EventsAsync());
        Assert.Equal(Encoding.UTF8.GetByteCount(first), await workspace.ReadOffsetAsync());

        await workspace.AppendTranscriptAsync(Encoding.UTF8.GetBytes(second[20..]));
        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);
        Assert.Equal(2, (await workspace.EventsAsync()).Count);
        Assert.Empty(workspace.Log.Warnings);
    }

    [Fact]
    public async Task FR01_TranscriptWithNoCompleteLineYet_StoresNothing()
    {
        await workspace.WriteTranscriptAsync(Encoding.UTF8.GetBytes(User("Never use var.").TrimEnd('\n')));

        Assert.Equal(IngestOutcome.NothingNew, (await workspace.IngestAsync()).Value);
        Assert.Equal(0, await workspace.ReadOffsetAsync());
    }

    // SPEC.md §7.1 step 3 (owner decision 2026-11-26): a missing transcript is recorded once per session in the log,
    // however many hook calls find it missing, and is no error.
    [Fact]
    public async Task FR01_MissingTranscript_IsLoggedOncePerSession_AndIsNoError()
    {
        var outcome = await workspace.IngestAsync();
        var again = await workspace.IngestAsync();
        var third = await workspace.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(
            [IngestOutcome.TranscriptMissing, IngestOutcome.TranscriptMissing, IngestOutcome.TranscriptMissing],
            new[] { outcome.Value, again.Value, third.Value.Outcome });
        var warning = Assert.Single(workspace.Log.Warnings);
        Assert.Contains(IngestWorkspace.SessionId, warning, StringComparison.Ordinal);
        Assert.Empty(await workspace.EventsAsync());
        Assert.Equal(0, await workspace.ReadOffsetAsync());
    }

    // SPEC.md §7.1 step 4 (decision P10): a stored offset past the end means the transcript was replaced. Reading
    // restarts at 0 with a warning, and lines already stored are not stored twice.
    [Fact]
    public async Task FR01_StoredOffsetPastTheEnd_RestartsAtZeroWithAWarning_WithoutStoringALineTwice()
    {
        var first = User("Never use var.");
        var second = Write(Path.Combine(workspace.RepoRoot, "a.ts"), "let a = 1;\n", 1);
        await workspace.WriteTranscriptAsync(Bytes(first, second, User("Or let.", 2)));
        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);
        var replacement = Bytes(first, second);
        await workspace.WriteTranscriptAsync(replacement);

        var restarted = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.Stored, restarted.Value);
        Assert.Equal(replacement.Length, await workspace.ReadOffsetAsync());
        Assert.Equal(
            [EventKind.UserMessage, EventKind.Edit, EventKind.UserMessage],
            (await workspace.EventsAsync()).Select(e => e.Kind));
        Assert.Single(await workspace.AiEditsAsync());
        var warning = Assert.Single(workspace.Log.Warnings);
        Assert.Contains(IngestWorkspace.SessionId, warning, StringComparison.Ordinal);
    }

    // FR-3, R-ERR-2: a skipped line is logged as a warning with its byte offset and reason, never its text.
    [Fact]
    public async Task FR03_SkippedLines_AreLoggedAsWarnings_WithoutTheirText_AndIngestContinues()
    {
        var first = User("Never use var.");
        const string Corrupt = "{\"type\":\"user\",\"message\":secret-looking-text\n";
        const string Unknown = "{\"type\":\"hologram\",\"timestamp\":\"2026-11-25T10:00:00.000Z\"}\n";
        await workspace.WriteTranscriptAsync(Bytes(first, Corrupt, Unknown, User("Use const.", 1)));

        var outcome = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.Stored, outcome.Value);
        Assert.Equal(2, (await workspace.EventsAsync()).Count);
        var warnings = workspace.Log.Warnings.ToList();
        Assert.Equal(2, warnings.Count);
        Assert.Contains(Encoding.UTF8.GetByteCount(first).ToString(System.Globalization.CultureInfo.InvariantCulture), warnings[0], StringComparison.Ordinal);
        Assert.Contains("MalformedLine", warnings[0], StringComparison.Ordinal);
        Assert.Contains("UnknownLineKind", warnings[1], StringComparison.Ordinal);
        Assert.All(warnings, warning => Assert.DoesNotContain("secret-looking-text", warning, StringComparison.Ordinal));
    }

    // SPEC.md §7.1 step 6, R-SEC-1, FR-15: every event is redacted before it is stored.
    [Fact]
    public async Task FR15_SecretsInTheTranscript_AreRedactedBeforeTheyAreStored()
    {
        var key = "sk-" + "ant-api03-" + new string('Q', 20) + "x7Y9z" + new string('w', 20);
        // A YAML key is found only at the start of a line, so it must be redacted before JSON escapes its line break.
        var yamlValue = "Zq8x" + "Vb2nKp4";
        var file = Path.Combine(workspace.RepoRoot, "src", "config.ts");
        await workspace.WriteTranscriptAsync(Bytes(
            User("Use this key: " + key),
            User("settings:\npassword: " + yamlValue),
            Edit(file, "const key = \"" + key + "\";", "const key = process.env.KEY;", 1),
            Write(file, "const key = \"" + key + "\";\n", 2),
            Bash("curl -H \"x-api-key: " + key + "\" https://example.invalid", 3),
            ReplyThenEdit("Done with " + key, file, "a", key, 4)));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var dump = await workspace.DumpAsync();
        Assert.DoesNotContain(key, dump, StringComparison.Ordinal);
        Assert.DoesNotContain(key[..30], dump, StringComparison.Ordinal);
        Assert.DoesNotContain(yamlValue, dump, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:anthropic-key]", dump, StringComparison.Ordinal);
        Assert.Equal(7, (await workspace.EventsAsync()).Count);
        Assert.Equal(3, (await workspace.AiEditsAsync()).Count);
    }

    // ARCHITECTURE.md §5, SPEC.md §7.1 step 6, R-CODE-10: an edit gives an events row and an ai_edits row with the same
    // key, a repo-relative forward-slash file, the model, the before hash (bare lowercase SHA-256) and the written text.
    [Fact]
    public async Task FR02_AnEdit_IsStoredAsAnEditEventAndAnAiEdit_WithARepoRelativeFile()
    {
        var file = Path.Combine(workspace.RepoRoot, "src", "sum.ts");
        var user = User("Fix sum.ts.");
        await workspace.WriteTranscriptAsync(Bytes(user, ReplyThenEdit("Fixing.", file, "var total = 0;", "let total = 0;", 5)));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var events = await workspace.EventsAsync();
        var lineOffset = Encoding.UTF8.GetByteCount(user);
        Assert.Equal(
            [(0L, 0, EventKind.UserMessage, (string?)null), (lineOffset, 0, EventKind.AiMessage, null), (lineOffset, 1, EventKind.Edit, "src/sum.ts")],
            events.Select(e => (e.LineOffset, e.Seq, e.Kind, e.File)));
        var edit = Assert.Single(await workspace.AiEditsAsync());
        Assert.Equal(
            new AiEdit(
                edit.Id, IngestWorkspace.SessionId, lineOffset, 1, Model, "src/sum.ts", Sha256("var total = 0;"), "let total = 0;",
                new DateTimeOffset(2026, 11, 25, 10, 0, 5, TimeSpan.Zero), AiEditSource.Live),
            edit);
    }

    // DECISIONS P2-2c, SPEC.md §7.1 step 6, ARCHITECTURE.md §5: the edit event's payload records replace_all as a JSON
    // boolean, true only for an Edit with replace_all; an ordinary Edit and a Write have it false.
    [Fact]
    public async Task FR02_TheEditEventPayload_RecordsReplaceAll()
    {
        var file = Path.Combine(workspace.RepoRoot, "a.ts");
        await workspace.WriteTranscriptAsync(Bytes(
            Write(file, "var a = 1;\nvar b = 2;\n"), Edit(file, "a = 1", "a = 3", 1), ReplaceAllEdit(file, "var", "let", 2)));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var payloads = (await workspace.EventsAsync()).Select(e => JsonDocument.Parse(e.PayloadJson).RootElement).ToList();
        Assert.Equal(
            [JsonValueKind.False, JsonValueKind.False, JsonValueKind.True],
            payloads.Select(p => p.GetProperty("replace_all").ValueKind));
        Assert.Equal("var", payloads[2].GetProperty("replaced").GetString());
    }

    [Fact]
    public async Task FR02_AWholeFileWrite_HasNoBeforeHash()
    {
        await workspace.WriteTranscriptAsync(Bytes(Write(Path.Combine(workspace.RepoRoot, "a.ts"), "let a = 1;\n")));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var edit = Assert.Single(await workspace.AiEditsAsync());
        Assert.Equal(("a.ts", (string?)null, "let a = 1;\n"), (edit.File, edit.BeforeHash, edit.AfterText));
    }

    // SPEC.md §7.1 step 6 (owner decision 2026-11-26): an edit outside the repository root is not an AI edit of this
    // repository. Only a tool-call event without the file path is kept, so no outside path is stored anywhere. A path
    // that is not fully qualified has no known place and counts as outside.
    [Theory]
    [InlineData("edit")]
    [InlineData("write")]
    [InlineData("relative")]
    public async Task FR02_AnEditOutsideTheRepository_IsAToolCallWithoutItsPath(string form)
    {
        var outsideFolder = Path.Combine(Path.GetDirectoryName(workspace.RepoRoot)!, "elsewhere-7f3a");
        var outside = Path.Combine(outsideFolder, "b.ts");
        var line = form switch
        {
            "edit" => Edit(outside, "var b;", "let b;"),
            "write" => Write(outside, "let b;"),
            _ => Write(Path.Combine("..", "elsewhere-7f3a", "b.ts"), "let b;"),
        };
        await workspace.WriteTranscriptAsync(Bytes(line));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        Assert.Empty(await workspace.AiEditsAsync());
        var stored = Assert.Single(await workspace.EventsAsync());
        Assert.Equal((EventKind.ToolCall, (string?)null), (stored.Kind, stored.File));
        var payload = JsonDocument.Parse(stored.PayloadJson).RootElement;
        Assert.Equal(form == "edit" ? "Edit" : "Write", payload.GetProperty("tool").GetString());
        var dump = await workspace.DumpAsync();
        Assert.DoesNotContain("elsewhere-7f3a", dump, StringComparison.Ordinal);
        Assert.DoesNotContain("let b;", dump, StringComparison.Ordinal);
    }

    // Review of T1.8 (B1): with a second redaction pass over the finished JSON, a URL ending one field and an @ starting
    // the next matched the connection-string pattern across the border and the stored payload no longer parsed.
    [Fact]
    public async Task FR15_AnEditWithAUrlBeforeAnAtSign_StoresAPayloadThatParses()
    {
        var file = Path.Combine(workspace.RepoRoot, "A.java");
        await workspace.WriteTranscriptAsync(Bytes(Edit(file, "// see https://docs.example.com", "@Override\nvoid f() {}")));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var payload = JsonDocument.Parse(Assert.Single(await workspace.EventsAsync()).PayloadJson).RootElement;
        Assert.Equal("// see https://docs.example.com", payload.GetProperty("replaced").GetString());
        Assert.Equal("@Override\nvoid f() {}", payload.GetProperty("written").GetString());
    }

    // Review of T1.8 (S1): every field is redacted on its own. A YAML key, or an .env line whose key is no secret name in
    // code (CREDENTIALS), is a secret only at the start of a line, which JSON escaping hides, so each field below would leak if it skipped its own redaction.
    [Theory]
    [InlineData("tool input", "yaml")]
    [InlineData("tool input", "env")]
    [InlineData("ai message", "yaml")]
    [InlineData("ai message", "env")]
    [InlineData("edit written", "yaml")]
    [InlineData("edit written", "env")]
    [InlineData("edit replaced", "yaml")]
    [InlineData("edit replaced", "env")]
    [InlineData("user message", "yaml")]
    public async Task FR15_ALineStartSecret_IsRedactedInEveryField(string field, string form)
    {
        var secret = "Zq8x" + "Vb2nKp4";
        var text = form == "yaml" ? "settings:\npassword: " + secret + "\n" : "A=1\nSERVICE_CREDENTIALS=" + secret + "\n";
        var file = Path.Combine(workspace.RepoRoot, "config.yml");
        var line = field switch
        {
            "tool input" => Bash("cat > x <<EOF\n" + text + "EOF"),
            "ai message" => ReplyThenEdit("Here it is:\n" + text, file, "a", "b"),
            "edit written" => Edit(file, "a", text),
            "edit replaced" => Edit(file, text, "b"),
            _ => User(text),
        };
        await workspace.WriteTranscriptAsync(Bytes(line));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var dump = await workspace.DumpAsync();
        Assert.DoesNotContain(secret, dump, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", dump, StringComparison.Ordinal);
        Assert.All(await workspace.EventsAsync(), e => JsonDocument.Parse(e.PayloadJson).Dispose());
    }

    // The payload of each event kind is JSON holding that kind's fields (events.payload_json).
    [Fact]
    public async Task EventPayloads_AreJsonWithTheFieldsOfTheirKind()
    {
        var file = Path.Combine(workspace.RepoRoot, "a.ts");
        await workspace.WriteTranscriptAsync(Bytes(
            User("Line one\nline \"two\""),
            ReplyThenEdit("Sure.", file, "var a;", "let a;", 1),
            Write(file, "let b;", 2),
            Bash("npm test", 3)));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var payloads = (await workspace.EventsAsync()).Select(e => JsonDocument.Parse(e.PayloadJson).RootElement).ToList();
        Assert.Equal("Line one\nline \"two\"", payloads[0].GetProperty("text").GetString());
        Assert.Equal((Model, "Sure."), (payloads[1].GetProperty("model").GetString(), payloads[1].GetProperty("text").GetString()));
        Assert.Equal(
            (Model, "Edit", "a.ts", "var a;", "let a;"),
            (payloads[2].GetProperty("model").GetString(), payloads[2].GetProperty("tool").GetString(),
             payloads[2].GetProperty("file").GetString(), payloads[2].GetProperty("replaced").GetString(),
             payloads[2].GetProperty("written").GetString()));
        Assert.Equal(JsonValueKind.Null, payloads[3].GetProperty("replaced").ValueKind);
        Assert.Equal((Model, "Bash"), (payloads[4].GetProperty("model").GetString(), payloads[4].GetProperty("tool").GetString()));
        Assert.Equal("npm test", JsonDocument.Parse(payloads[4].GetProperty("input").GetString()!).RootElement.GetProperty("command").GetString());
    }

    // SPEC.md §7.1 step 4 (owner decision 2026-12-08): one call reads at most the per-call limit, stores it, moves the
    // offset only past what it read and says more may be there; the next call goes on from that offset.
    [Fact]
    public async Task FR01_ALargeTranscript_IsIngestedInBatches_EachGoingOnWhereTheLastStopped()
    {
        var first = User("one", 1);
        var second = User("two", 2);
        var third = User("3", 3);
        await workspace.WriteTranscriptAsync(Bytes(first, second, third));
        var parser = new ClaudeCodeTranscriptParser(ClaudeCodeTranscriptParser.MaxLineBytes, Encoding.UTF8.GetByteCount(first) + 1);

        var batch1 = await workspace.CreateIngest(parser: parser).IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token);
        var offset1 = await workspace.ReadOffsetAsync();
        var batch2 = await workspace.CreateIngest(parser: parser).IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token);

        Assert.Equal((IngestOutcome.Stored, true), (batch1.Value.Outcome, batch1.Value.More));
        Assert.Equal(Encoding.UTF8.GetByteCount(first + second), offset1);
        Assert.Equal((IngestOutcome.Stored, false), (batch2.Value.Outcome, batch2.Value.More));
        Assert.Equal(Bytes(first, second, third).Length, await workspace.ReadOffsetAsync());
        Assert.Equal(3, (await workspace.EventsAsync()).Count);
    }

    // SPEC.md §7.1 step 3, owner decision Q7 (2026-12-08): a FIFO in place of the transcript is never opened, because
    // opening one for reading waits for a writer. It reports a length of 0, so there is nothing to read.
    [Fact]
    public async Task FR01_ATranscriptThatIsAFifo_IsNeverOpened_AndNothingIsStored()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no FIFO in the file system; this runs on Linux and macOS.");
        Assert.Equal(0, await Fifo.CreateAsync(workspace.TranscriptPath));

        var ingest = workspace.IngestAsync();
        var finished = await Task.WhenAny(ingest, Task.Delay(TimeSpan.FromSeconds(10), Token));

        Assert.Same(ingest, finished);
        Assert.Equal(IngestOutcome.NothingNew, (await ingest).Value);
        Assert.Empty(await workspace.EventsAsync());
    }

    // SPEC.md §7.1 step 3: a transcript the hook names may be a link, and its length is the length of the file it points
    // to. On Windows a link's own length is 0, which must not read as "no content". Creating a link needs developer mode
    // or admin rights on Windows; where the OS refuses, the test is skipped with that reason.
    [Fact]
    public async Task FR01_ATranscriptThatIsASymlink_IsRead()
    {
        var target = Path.Combine(workspace.ClaudeFolder, "elsewhere.jsonl");
        await File.WriteAllBytesAsync(target, Bytes(User("Never use var.")), Token);
        LinkTranscriptOrSkip(target);

        var outcome = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.Stored, outcome.Value);
        Assert.Equal([EventKind.UserMessage], (await workspace.EventsAsync()).Select(e => e.Kind));
    }

    // SPEC.md §7.1 steps 3 and 4: after lines were read, the transcript becomes a link that cannot be resolved (one that
    // points at itself) or whose target does not exist. It is missing, not replaced: the offset stays where it was.
    [Theory]
    [InlineData("self-loop")]
    [InlineData("dangling")]
    public async Task FR01_ATranscriptThatBecomesAnUnresolvableLink_IsMissing_AndTheOffsetIsUnchanged(string kind)
    {
        var first = Bytes(User("Never use var."));
        await workspace.WriteTranscriptAsync(first);
        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);
        File.Delete(workspace.TranscriptPath);
        LinkTranscriptOrSkip(kind == "self-loop" ? workspace.TranscriptPath : Path.Combine(workspace.ClaudeFolder, "nothing-here.jsonl"));

        var outcome = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.TranscriptMissing, outcome.Value);
        Assert.Equal(first.Length, await workspace.ReadOffsetAsync());
    }

    // SPEC.md §7.1 step 3: a transcript path that names a folder is a missing transcript.
    [Fact]
    public async Task FR01_ATranscriptPathThatIsAFolder_IsMissing()
    {
        Directory.CreateDirectory(workspace.TranscriptPath);

        Assert.Equal(IngestOutcome.TranscriptMissing, (await workspace.IngestAsync()).Value);
    }

    // SPEC.md §7.1 step 4 (review of T1.19): a transcript cut to nothing after lines were read was replaced; the offset goes
    // back to 0 without opening the file, so lines written into it later are read from the start, not from the old offset (an
    // empty file is never opened: a FIFO or device also reports a length of 0).
    [Fact]
    public async Task FR01_ATranscriptTruncatedToNothing_IsReplaced_AndTheOffsetGoesBackToZero()
    {
        var first = User("Never use var.");
        await workspace.WriteTranscriptAsync(Bytes(first, User("Or let.", 1)));
        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);
        await workspace.WriteTranscriptAsync([]);

        var emptied = await workspace.IngestAsync();

        Assert.Equal(IngestOutcome.Stored, emptied.Value);
        Assert.Equal(0, await workspace.ReadOffsetAsync());
        Assert.Contains(workspace.Log.Warnings, warning => warning.Contains(IngestWorkspace.SessionId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASessionThatIsNotStored_StoresNothing()
    {
        using var empty = await IngestWorkspace.CreateAsync(registerSession: false);

        var outcome = await empty.CreateIngest().IngestAsync(empty.RepoRoot, IngestWorkspace.SessionId, Token);

        Assert.Equal(IngestOutcome.SessionNotStored, outcome.Value.Outcome);
    }

    // Reviewer note carried to T1.8: two hooks of one session running at once never store a line twice.
    [Fact]
    public async Task FR01_TwoParallelIngests_OfOneSession_StoreEachLineOnce()
    {
        var bytes = await ReadFixtureAsync(RealFixture, workspace.RepoRoot);
        await workspace.WriteTranscriptAsync(bytes);

        var outcomes = await Task.WhenAll(
            Task.Run(() => workspace.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token), Token),
            Task.Run(() => workspace.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token), Token));

        Assert.All(outcomes, outcome => Assert.True(outcome.IsSuccess));
        Assert.Contains(IngestOutcome.Stored, outcomes.Select(outcome => outcome.Value.Outcome));
        Assert.Equal(7, (await workspace.EventsAsync()).Count);
        Assert.Equal(2, (await workspace.AiEditsAsync()).Count);
        Assert.Equal(bytes.Length, await workspace.ReadOffsetAsync());
    }

    // SPEC.md §5.7, §6: a database another process keeps locked is DatabaseBusy, so a hook can fail open.
    [Fact]
    public async Task FR01_DatabaseLockedByAnotherProcess_IsDatabaseBusy_AndNothingIsStored()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var.")));
        var shortWait = new SqliteConnectionFactory(Path.Combine(workspace.RepoRoot, ".tenet", "tenet.db"), TimeSpan.FromMilliseconds(250));
        Result<IngestReport> outcome;
        await using (var holder = await workspace.Connections.OpenAsync(Token))
        await using (holder.BeginTransaction(deferred: false))
        {
            outcome = await workspace.CreateIngest(shortWait).IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token);
        }

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseBusy, outcome.Error.Code);
        Assert.Empty(await workspace.EventsAsync());
        Assert.Equal(0, await workspace.ReadOffsetAsync());
    }

    // Creating a link needs developer mode or admin rights on Windows; where the OS refuses, the test is skipped with that
    // reason, never passed silently.
    private void LinkTranscriptOrSkip(string target)
    {
        try
        {
            File.CreateSymbolicLink(workspace.TranscriptPath, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Skip($"This OS refused to create a symbolic link ({exception.GetType().Name}): on Windows that needs developer mode or admin rights.");
        }
    }

    // The fixture was recorded in C:\work\demo; its paths are moved into this test's repository folder, so its edits are
    // inside the repository on every OS.
    private static Task<byte[]> ReadFixtureAsync(string name, string repoRoot) =>
        Task.FromResult(Encoding.UTF8.GetBytes(ClaudeCodeTranscriptFixtures.ReadMovedTo(name, repoRoot)));

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // Row ids depend on insert order, not on content.
    private static IEnumerable<Event> EventRows(IEnumerable<Event> events) => events.Select(e => e with { Id = 0 });

    private static IEnumerable<AiEdit> EditRows(IEnumerable<AiEdit> edits) => edits.Select(e => e with { Id = 0 });
}
