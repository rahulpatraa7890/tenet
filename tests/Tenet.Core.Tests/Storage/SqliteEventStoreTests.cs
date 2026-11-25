using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Tests.Redaction;

namespace Tenet.Core.Tests.Storage;

// IEventStore (SPEC.md §6, §7.1 steps 4 and 6) against a real temp-file database.
public sealed class SqliteEventStoreTests : IAsyncLifetime
{
    private const string S1 = TestKeys.Session1;
    private const string S2 = TestKeys.Session2;
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 15, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteEventStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteEventStore(database.Connections);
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
    public async Task Add_ThenList_ReturnsTheEventsOfThatSessionInTheOrderStored()
    {
        var first = await store.AddAsync(NewEvent(S1, 0, 0, EventKind.UserMessage, null, "{\"text\":\"use let\"}"), Token);
        await store.AddAsync(NewEvent(S2, 0, 0, EventKind.AiMessage, null, "{}"), Token);
        await store.AddAsync(NewEvent(S1, 120, 1, EventKind.Edit, "src/a.ts", "{\"new\":\"let x\"}"), Token);

        var events = (await store.ListBySessionAsync(S1, Token)).Value;

        Assert.True(first.IsSuccess);
        Assert.True(first.Value);
        Assert.Equal(2, events.Count);
        Assert.True(events[1].Id > events[0].Id);
        Assert.Equal(
            [
                new Event(events[0].Id, S1, 0, 0, At, EventKind.UserMessage, null, "{\"text\":\"use let\"}"),
                new Event(events[1].Id, S1, 120, 1, At, EventKind.Edit, "src/a.ts", "{\"new\":\"let x\"}"),
            ],
            events);
    }

    [Fact]
    public async Task List_ForASessionWithNoEvents_IsEmpty()
    {
        Assert.Empty((await store.ListBySessionAsync(S2, Token)).Value);
    }

    // ARCHITECTURE.md §5: events.kind is user_msg, ai_msg, tool_call or edit.
    [Theory]
    [InlineData(EventKind.UserMessage, "user_msg")]
    [InlineData(EventKind.AiMessage, "ai_msg")]
    [InlineData(EventKind.ToolCall, "tool_call")]
    [InlineData(EventKind.Edit, "edit")]
    public async Task Add_StoresTheKindWithItsDataModelName(EventKind kind, string stored)
    {
        await store.AddAsync(NewEvent(S1, 0, 0, kind, null, "{}"), Token);

        Assert.Equal(stored, await database.ScalarAsync("SELECT kind FROM events;"));
        Assert.Equal(kind, Assert.Single((await store.ListBySessionAsync(S1, Token)).Value).Kind);
    }

    // SPEC.md §7.1 step 4: a transcript line read again (offset restarted at 0) is skipped, not stored twice.
    [Fact]
    public async Task FR01_Add_TheSameSessionLineAndSeqAgain_IsSkippedAndKeepsTheFirst()
    {
        await store.AddAsync(NewEvent(S1, 64, 2, EventKind.UserMessage, null, "{\"first\":1}"), Token);

        var again = await store.AddAsync(NewEvent(S1, 64, 2, EventKind.UserMessage, null, "{\"second\":2}"), Token);

        Assert.True(again.IsSuccess);
        Assert.False(again.Value);
        Assert.Equal("{\"first\":1}", Assert.Single((await store.ListBySessionAsync(S1, Token)).Value).PayloadJson);
    }

    [Fact]
    public async Task Add_TheSameLineWithAnotherSeqOrSession_IsStored()
    {
        await store.AddAsync(NewEvent(S1, 64, 0, EventKind.AiMessage, null, "{}"), Token);

        Assert.True((await store.AddAsync(NewEvent(S1, 64, 1, EventKind.ToolCall, null, "{}"), Token)).Value);
        Assert.True((await store.AddAsync(NewEvent(S2, 64, 0, EventKind.AiMessage, null, "{}"), Token)).Value);
        Assert.Equal(2, ((await store.ListBySessionAsync(S1, Token)).Value).Count);
    }

    [Fact]
    public async Task Add_ASessionIdThatIsNotAKey_IsRefused()
    {
        var added = await store.AddAsync(NewEvent("not a key", 0, 0, EventKind.Edit, null, "{}"), Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM events;"));
    }

    // R-SEC-1: what reaches the table is the redactor's output, so a secret in a transcript line is never stored.
    [Fact]
    public async Task FR15_ASecretInThePayload_IsStoredRedacted()
    {
        var secret = FakeSecret.Filler(24);

        await store.AddAsync(NewEvent(S1, 0, 0, EventKind.UserMessage, null, $"{{\"text\":\"token = '{secret}'\"}}"), Token);

        var stored = (string)(await database.ScalarAsync("SELECT payload_json FROM events;"))!;
        Assert.DoesNotContain(secret, stored, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:assignment]", stored, StringComparison.Ordinal);
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewEvent NewEvent(string sessionId, long lineOffset, int seq, EventKind kind, string? file, string payloadJson) => new(
        sessionId,
        lineOffset,
        seq,
        At,
        kind,
        file is null ? null : database.Redact(file),
        database.Redact(payloadJson));
}
