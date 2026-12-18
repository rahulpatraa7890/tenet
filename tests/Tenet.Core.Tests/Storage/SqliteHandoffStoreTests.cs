using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// IHandoffStore and IHandoffSourceStore (SPEC.md §7.10; DECISIONS P5-3 f, g) against a real temp-file database.
public sealed class SqliteHandoffStoreTests : IAsyncLifetime
{
    private const string S1 = TestKeys.Session1;
    private const string S2 = TestKeys.Session2;
    private const string ThirdSha = "cccccccccccccccccccccccccccccccccccccccc";
    private static readonly DateTimeOffset At = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteHandoffStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteHandoffStore(database.Connections);
        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { S1, S2 })
        {
            Assert.True((await sessions.AddAsync(
                new NewSession(id, AiTool.ClaudeCode, database.Redact("m"), null, At), Token)).IsSuccess);
        }
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR13_Save_ThenList_ReturnsTheState()
    {
        var saved = await store.SaveAsync(
            new HandoffState(S1, R("Add sum."), [R("Write sum"), R("Test sum")], R("Commit"), [R("src/a.ts")], [R("Never use var.")]),
            At,
            Token);

        Assert.True(saved.IsSuccess);
        var handoff = Assert.Single(await ListAsync(At));
        Assert.Equal(
            (S1, "Add sum.", "Commit", At),
            (handoff.SessionId, handoff.Task, handoff.NextStep, handoff.UpdatedAt));
        Assert.Equal(["Write sum", "Test sum"], handoff.Done);
        Assert.Equal(["src/a.ts"], handoff.HalfDoneFiles);
        Assert.Equal(["Never use var."], handoff.RejectedApproaches);
    }

    [Fact]
    public async Task FR13_NoData_IsStoredAsNullAndEmptyArrays()
    {
        Assert.True((await store.SaveAsync(Empty(S1), At, Token)).IsSuccess);

        Assert.Equal("[]|[]|[]|", await database.ScalarAsync(
            "SELECT done_json || '|' || half_done_json || '|' || rejected_json || '|' || COALESCE(task, '') || COALESCE(next_step, '') FROM handoffs;"));
        var handoff = Assert.Single(await ListAsync(At));
        Assert.Null(handoff.Task);
        Assert.Null(handoff.NextStep);
        Assert.Empty(handoff.Done);
    }

    [Fact]
    public async Task FR13_SaveAgain_ReplacesTheSessionsRow()
    {
        await store.SaveAsync(Empty(S1) with { Task = R("first") }, At, Token);

        await store.SaveAsync(Empty(S1) with { Task = R("second") }, At.AddMinutes(1), Token);

        var handoff = Assert.Single(await ListAsync(At));
        Assert.Equal(("second", At.AddMinutes(1)), (handoff.Task, handoff.UpdatedAt));
    }

    [Fact]
    public async Task ListUpdatedSince_KeepsRowsAtOrAfterTheTime_NewestFirst()
    {
        await store.SaveAsync(Empty(S1), At.AddDays(-8), Token);
        await store.SaveAsync(Empty(S2), At, Token);

        Assert.Equal([S2], (await ListAsync(At)).Select(handoff => handoff.SessionId));
        Assert.Equal(
            [S2, S1], (await ListAsync(At.AddDays(-8))).Select(handoff => handoff.SessionId));
    }

    // T5.4 review: one query joins each handoff to its session's stored tool word and model, so HANDOFF.md needs no read
    // per session.
    [Fact]
    public async Task FR14_ListUpdatedSince_CarriesTheSessionsToolWordAndModel()
    {
        await store.SaveAsync(Empty(S1), At, Token);

        var entry = Assert.Single((await store.ListUpdatedSinceAsync(At, 10, Token)).Value);

        Assert.Equal((S1, "claude-code", "m"), (entry.Handoff.SessionId, entry.Tool, entry.Model));
    }

    // T5.4 review: never more rows than the caller can use (HANDOFF.md's 64 KiB holds a bounded number of sections).
    [Fact]
    public async Task FR14_ListUpdatedSince_ReturnsAtMostTheLimit_TheNewest()
    {
        await store.SaveAsync(Empty(S1), At, Token);
        await store.SaveAsync(Empty(S2), At.AddMinutes(1), Token);

        var entries = (await store.ListUpdatedSinceAsync(At, 1, Token)).Value;

        Assert.Equal([S2], entries.Select(entry => entry.Handoff.SessionId));
    }

    // The window query searches the updated_at index and finds each session by its key: no scan of either table and no
    // sort of its own.
    [Fact]
    public async Task FR14_ListUpdatedSince_UsesTheIndexes()
    {
        var plan = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + SqliteHandoffStore.SelectUpdatedSince;
        command.Parameters.AddWithValue("$since", "2026-12-05T10:00:00.0000000+00:00");
        command.Parameters.AddWithValue("$limit", 10);
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            plan.Add(reader.GetString(3));
        }

        Assert.Contains(plan, step => step.Contains("USING INDEX handoffs_updated_at", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, step => step.StartsWith("SCAN", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, step => step.Contains("TEMP B-TREE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Save_WithABadSessionId_IsKeyFormatInvalid()
    {
        var saved = await store.SaveAsync(Empty("NOT A SESSION"), At, Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, saved.Error.Code);
    }

    [Fact]
    public async Task NewestUserMessage_IsTheLastInTranscriptOrder_OfThisSessionOnly()
    {
        await AddEventAsync(S1, 500, 0, EventKind.UserMessage, Text("newest"));
        await AddEventAsync(S1, 100, 1, EventKind.UserMessage, Text("older"));
        await AddEventAsync(S1, 500, 1, EventKind.AiMessage, Text("not a user message"));
        await AddEventAsync(S2, 900, 0, EventKind.UserMessage, Text("other session"));

        Assert.Equal("newest", (await store.GetNewestUserMessageAsync(S1, Token)).Value);
    }

    [Fact]
    public async Task NewestUserMessage_IsNull_WhenThereIsNone_OrItHasNoText()
    {
        Assert.Null((await store.GetNewestUserMessageAsync(S1, Token)).Value);

        await AddEventAsync(S1, 0, 0, EventKind.UserMessage, database.Redact("not json"));

        Assert.Null((await store.GetNewestUserMessageAsync(S1, Token)).Value);
    }

    [Fact]
    public async Task NewestToolInput_IsTheInputOfTheLastCallOfThatTool()
    {
        await AddEventAsync(S1, 100, 0, EventKind.ToolCall, Call("TodoWrite", """{"todos":[]}"""));
        await AddEventAsync(S1, 200, 0, EventKind.ToolCall, Call("TodoWrite", """{"todos":[{"content":"a","status":"pending"}]}"""));
        await AddEventAsync(S1, 300, 0, EventKind.ToolCall, Call("Read", """{"file_path":"a.ts"}"""));
        await AddEventAsync(S2, 400, 0, EventKind.ToolCall, Call("TodoWrite", """{"todos":[]}"""));

        Assert.Equal(
            """{"todos":[{"content":"a","status":"pending"}]}""",
            (await store.GetNewestToolInputAsync(S1, "TodoWrite", Token)).Value);
        Assert.Null((await store.GetNewestToolInputAsync(S2, "Read", Token)).Value);
    }

    // The query skips payloads that do not hold the tool's name before any JSON function runs (T5.3 review); a payload
    // that holds the name elsewhere, or a longer tool name, is still not a call of that tool.
    [Fact]
    public async Task NewestToolInput_MatchesTheToolNameExactly_NotTextThatHoldsIt()
    {
        await AddEventAsync(S1, 100, 0, EventKind.ToolCall, Call("TodoWrite", """{"todos":[]}"""));
        await AddEventAsync(S1, 200, 0, EventKind.ToolCall, Call("Read", """{"file_path":"TodoWrite.md"}"""));
        await AddEventAsync(S1, 300, 0, EventKind.ToolCall, Call("TodoWriteV2", """{"todos":[{"content":"x","status":"pending"}]}"""));
        await AddEventAsync(S1, 400, 0, EventKind.ToolCall, database.Redact("TodoWrite but not JSON"));

        Assert.Equal("""{"todos":[]}""", (await store.GetNewestToolInputAsync(S1, "TodoWrite", Token)).Value);
        Assert.Null((await store.GetNewestToolInputAsync(S2, "TodoWrite", Token)).Value);
    }

    // A commit row whose files_json is not JSON (the store never writes one) lists no file; the query does not fail.
    [Fact]
    public async Task EditedFiles_ACommitWithFilesJsonThatIsNotJson_ListsNoFile()
    {
        await new SqliteAiEditStore(database.Connections).AddAsync(AiEdit(S1, 1, "src/a.ts", At), Token);
        await database.ExecuteAsync(
            $"INSERT INTO commits (sha, ts, author, message, files_json) VALUES ('{TestKeys.Sha}', '{At.AddMinutes(1):O}', 'a', 'm', 'not json src/a.ts');");

        Assert.Equal([new EditedFile("src/a.ts", At, null)], (await store.ListEditedFilesAsync(S1, Token)).Value);
    }

    // The newest commit time is found in one pass over the commits for all edited files at once (T5.3 review).
    [Fact]
    public async Task EditedFiles_ManyFiles_EachGetsItsOwnNewestCommit()
    {
        var aiEdits = new SqliteAiEditStore(database.Connections);
        var commits = new SqliteCommitStore(database.Connections);
        for (var i = 0; i < 3; i++)
        {
            await aiEdits.AddAsync(AiEdit(S1, i, $"f{i}.ts", At.AddMinutes(10)), Token);
        }

        await commits.AddAsync(Commit(TestKeys.Sha, At.AddMinutes(1), "f0.ts", "f1.ts"), Token);
        await commits.AddAsync(Commit(TestKeys.OtherSha, At.AddMinutes(20), "f1.ts", "other.ts"), Token);

        var files = (await store.ListEditedFilesAsync(S1, Token)).Value.OrderBy(file => file.File, StringComparer.Ordinal);

        Assert.Equal(
            [
                new EditedFile("f0.ts", At.AddMinutes(10), At.AddMinutes(1)),
                new EditedFile("f1.ts", At.AddMinutes(10), At.AddMinutes(20)),
                new EditedFile("f2.ts", At.AddMinutes(10), null),
            ],
            files);
    }

    [Fact]
    public async Task EditedFiles_HaveTheirNewestEdit_AndTheNewestCommitListingThemExactly()
    {
        var aiEdits = new SqliteAiEditStore(database.Connections);
        await aiEdits.AddAsync(AiEdit(S1, 1, "src/a.ts", At), Token);
        await aiEdits.AddAsync(AiEdit(S1, 2, "src/a.ts", At.AddMinutes(5)), Token);
        await aiEdits.AddAsync(AiEdit(S1, 3, "src/b.ts", At), Token);
        await aiEdits.AddAsync(AiEdit(S2, 4, "src/c.ts", At), Token);
        var commits = new SqliteCommitStore(database.Connections);
        await commits.AddAsync(Commit(TestKeys.Sha, At.AddMinutes(1), "src/a.ts", "SRC/B.TS"), Token);
        await commits.AddAsync(Commit(TestKeys.OtherSha, At.AddMinutes(3), "src/a.ts"), Token);
        await commits.AddAsync(Commit(ThirdSha, At.AddMinutes(2), "src/a.ts"), Token);

        var files = (await store.ListEditedFilesAsync(S1, Token)).Value.OrderBy(file => file.File, StringComparer.Ordinal);

        Assert.Equal(
            [new EditedFile("src/a.ts", At.AddMinutes(5), At.AddMinutes(3)), new EditedFile("src/b.ts", At, null)],
            files);
    }

    [Fact]
    public async Task ChatRuleStatements_AreOldestFirst_ByTimeThenId_ChatOnly()
    {
        using var fixture = await CorrectionStoreFixture.CreateAsync();
        var corrections = fixture.Corrections;
        var source = new SqliteHandoffStore(fixture.Database.Connections);
        await fixture.StoreAsync(fixture.Chat(S1, 30, ruleStatement: "third") with { Timestamp = CorrectionStoreFixture.At.AddMinutes(1) });
        await fixture.StoreAsync(fixture.Chat(S1, 10, ruleStatement: "first"));
        await fixture.StoreAsync(fixture.Chat(S1, 20, ruleStatement: "second"));
        await fixture.StoreAsync(fixture.Chat(S2, 50, ruleStatement: "other session"));
        await corrections.AddAsync(fixture.Silent(S1, TestKeys.Sha, 0), Token);

        Assert.Equal(["first", "second", "third"], (await source.ListChatRuleStatementsAsync(S1, Token)).Value);
    }

    private static HandoffState Empty(string sessionId) => new(sessionId, null, [], null, [], []);

    private async Task<IReadOnlyList<Tenet.Core.Domain.Handoff>> ListAsync(DateTimeOffset since) =>
        [.. (await store.ListUpdatedSinceAsync(since, 100, Token)).Value.Select(entry => entry.Handoff)];

    private Redacted<string> R(string text) => database.Redact(text);

    private Redacted<string> Text(string text) => new RedactedJson().Add("text", R(text)).Build();

    private Redacted<string> Call(string tool, string input) =>
        new RedactedJson().Add("model", R("m")).Add("tool", R(tool)).Add("input", R(input)).Build();

    private NewAiEdit AiEdit(string sessionId, long lineOffset, string file, DateTimeOffset at) =>
        new(sessionId, lineOffset, 0, R("m"), R(file), null, R("x"), at, AiEditSource.Live);

    private NewCommit Commit(string sha, DateTimeOffset at, params string[] files) =>
        new(sha, null, at, R("a"), R("m"), [.. files.Select(R)]);

    private async Task AddEventAsync(string sessionId, long lineOffset, int seq, EventKind kind, Redacted<string> payload) =>
        Assert.True((await new SqliteEventStore(database.Connections).AddAsync(
            new NewEvent(sessionId, lineOffset, seq, At, kind, null, payload), Token)).Value);

    private static CancellationToken Token => StoreDatabase.Token;
}
