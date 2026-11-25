using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// IAiEditStore (SPEC.md §6, §7.1 step 6, §7.18 step 5) against a real temp-file database.
public sealed class SqliteAiEditStoreTests : IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 20, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteAiEditStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteAiEditStore(database.Connections);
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
    public async Task FR02_Add_ThenList_ReturnsWhatTheAiWrote()
    {
        var id = await store.AddAsync(NewAiEdit("s1", "sha256:ab12", AiEditSource.Live), Token);
        await store.AddAsync(NewAiEdit("s2", null, AiEditSource.Live), Token);

        var edits = await store.ListBySessionAsync("s1", Token);

        Assert.Equal(
            [new AiEdit(id, "s1", "claude-sonnet-4", "src/routes/orders.ts", "sha256:ab12", "let total = 0;", At, AiEditSource.Live)],
            edits);
    }

    [Fact]
    public async Task Add_AWholeFileWrite_StoresNoBeforeHash()
    {
        await store.AddAsync(NewAiEdit("s1", null, AiEditSource.Live), Token);

        Assert.Null(Assert.Single(await store.ListBySessionAsync("s1", Token)).BeforeHash);
    }

    // ARCHITECTURE.md §5 and SPEC.md §7.18: AI edits read by history import are kept apart from live ones (FR-26
    // counts only live edits).
    [Theory]
    [InlineData(AiEditSource.Live, "live")]
    [InlineData(AiEditSource.History, "history")]
    public async Task FR23_Add_StoresTheSourceWithItsDataModelName(AiEditSource source, string stored)
    {
        await store.AddAsync(NewAiEdit("s1", null, source), Token);

        Assert.Equal(stored, await database.ScalarAsync("SELECT source FROM ai_edits;"));
        Assert.Equal(source, Assert.Single(await store.ListBySessionAsync("s1", Token)).Source);
    }

    [Fact]
    public async Task List_ForASessionWithNoAiEdits_IsEmpty()
    {
        Assert.Empty(await store.ListBySessionAsync("s2", Token));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewAiEdit NewAiEdit(string sessionId, string? beforeHash, AiEditSource source) => new(
        database.Redact(sessionId),
        database.Redact("claude-sonnet-4"),
        database.Redact("src/routes/orders.ts"),
        beforeHash is null ? null : database.Redact(beforeHash),
        database.Redact("let total = 0;"),
        At,
        source);
}
