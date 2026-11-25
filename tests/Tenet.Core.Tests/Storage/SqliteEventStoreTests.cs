using Tenet.Core.Domain;
using Tenet.Core.Storage;
using Tenet.Core.Tests.Redaction;

namespace Tenet.Core.Tests.Storage;

// IEventStore (SPEC.md §6, §7.1 step 6) against a real temp-file database.
public sealed class SqliteEventStoreTests : IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 15, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteEventStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteEventStore(database.Connections);
        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { "s1", "s2" })
        {
            await sessions.AddAsync(
                new NewSession(database.Redact(id), AiTool.ClaudeCode, database.Redact("m"), null, At), Token);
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
        var first = await store.AddAsync(NewEvent("s1", EventKind.UserMessage, null, "{\"text\":\"use let\"}"), Token);
        await store.AddAsync(NewEvent("s2", EventKind.AiMessage, null, "{}"), Token);
        var second = await store.AddAsync(NewEvent("s1", EventKind.Edit, "src/a.ts", "{\"new\":\"let x\"}"), Token);

        var events = await store.ListBySessionAsync("s1", Token);

        Assert.True(second > first);
        Assert.Equal(
            [
                new Event(first, "s1", At, EventKind.UserMessage, null, "{\"text\":\"use let\"}"),
                new Event(second, "s1", At, EventKind.Edit, "src/a.ts", "{\"new\":\"let x\"}"),
            ],
            events);
    }

    [Fact]
    public async Task List_ForASessionWithNoEvents_IsEmpty()
    {
        Assert.Empty(await store.ListBySessionAsync("s2", Token));
    }

    // ARCHITECTURE.md §5: events.kind is user_msg, ai_msg, tool_call or edit.
    [Theory]
    [InlineData(EventKind.UserMessage, "user_msg")]
    [InlineData(EventKind.AiMessage, "ai_msg")]
    [InlineData(EventKind.ToolCall, "tool_call")]
    [InlineData(EventKind.Edit, "edit")]
    public async Task Add_StoresTheKindWithItsDataModelName(EventKind kind, string stored)
    {
        await store.AddAsync(NewEvent("s1", kind, null, "{}"), Token);

        Assert.Equal(stored, await database.ScalarAsync("SELECT kind FROM events;"));
        Assert.Equal(kind, Assert.Single(await store.ListBySessionAsync("s1", Token)).Kind);
    }

    // R-SEC-1: what reaches the table is the redactor's output, so a secret in a transcript line is never stored.
    [Fact]
    public async Task FR15_ASecretInThePayload_IsStoredRedacted()
    {
        var secret = FakeSecret.Filler(24);

        await store.AddAsync(NewEvent("s1", EventKind.UserMessage, null, $"{{\"text\":\"token = '{secret}'\"}}"), Token);

        var stored = (string)(await database.ScalarAsync("SELECT payload_json FROM events;"))!;
        Assert.DoesNotContain(secret, stored, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:assignment]", stored, StringComparison.Ordinal);
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewEvent NewEvent(string sessionId, EventKind kind, string? file, string payloadJson) => new(
        database.Redact(sessionId),
        At,
        kind,
        file is null ? null : database.Redact(file),
        database.Redact(payloadJson));
}
