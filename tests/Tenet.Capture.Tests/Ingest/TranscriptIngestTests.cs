using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
        var bytes = await ReadFixtureAsync(RealFixture);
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
        var bytes = await ReadFixtureAsync(RealFixture);
        using var full = await IngestWorkspace.CreateAsync();
        await full.WriteTranscriptAsync(bytes);
        Assert.True((await full.IngestAsync()).IsSuccess);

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

    // SPEC.md §7.1 step 3: a missing transcript is recorded once in the log and is no error.
    [Fact]
    public async Task FR01_MissingTranscript_IsLoggedOnce_AndIsNoError()
    {
        var outcome = await workspace.IngestAsync();

        Assert.True(outcome.IsSuccess);
        Assert.Equal(IngestOutcome.TranscriptMissing, outcome.Value);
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

    [Fact]
    public async Task FR02_AWholeFileWrite_HasNoBeforeHash()
    {
        await workspace.WriteTranscriptAsync(Bytes(Write(Path.Combine(workspace.RepoRoot, "a.ts"), "let a = 1;\n")));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        var edit = Assert.Single(await workspace.AiEditsAsync());
        Assert.Equal(("a.ts", (string?)null, "let a = 1;\n"), (edit.File, edit.BeforeHash, edit.AfterText));
    }

    // A file outside the repository has no repo-relative form; it keeps its full path, with forward slashes.
    [Fact]
    public async Task FR02_AnEditOutsideTheRepository_KeepsItsFullPath()
    {
        var outside = Path.Combine(Path.GetDirectoryName(workspace.RepoRoot)!, "elsewhere", "b.ts");
        await workspace.WriteTranscriptAsync(Bytes(Write(outside, "x")));

        Assert.Equal(IngestOutcome.Stored, (await workspace.IngestAsync()).Value);

        Assert.Equal(outside.Replace('\\', '/'), Assert.Single(await workspace.AiEditsAsync()).File);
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

    [Fact]
    public async Task ASessionThatIsNotStored_StoresNothing()
    {
        using var empty = await IngestWorkspace.CreateAsync(registerSession: false);

        var outcome = await empty.CreateIngest().IngestAsync(empty.RepoRoot, IngestWorkspace.SessionId, Token);

        Assert.Equal(IngestOutcome.SessionNotStored, outcome.Value);
    }

    // Reviewer note carried to T1.8: two hooks of one session running at once never store a line twice.
    [Fact]
    public async Task FR01_TwoParallelIngests_OfOneSession_StoreEachLineOnce()
    {
        var bytes = await ReadFixtureAsync(RealFixture);
        await workspace.WriteTranscriptAsync(bytes);

        var outcomes = await Task.WhenAll(
            Task.Run(() => workspace.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token), Token),
            Task.Run(() => workspace.CreateIngest().IngestAsync(workspace.RepoRoot, IngestWorkspace.SessionId, Token), Token));

        Assert.All(outcomes, outcome => Assert.True(outcome.IsSuccess));
        Assert.Contains(IngestOutcome.Stored, outcomes.Select(outcome => outcome.Value));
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
        Result<IngestOutcome> outcome;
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

    private static Task<byte[]> ReadFixtureAsync(string name) =>
        File.ReadAllBytesAsync(Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "claude-code", name), Token);

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // Row ids depend on insert order, not on content.
    private static IEnumerable<Event> EventRows(IEnumerable<Event> events) => events.Select(e => e with { Id = 0 });

    private static IEnumerable<AiEdit> EditRows(IEnumerable<AiEdit> edits) => edits.Select(e => e with { Id = 0 });
}
