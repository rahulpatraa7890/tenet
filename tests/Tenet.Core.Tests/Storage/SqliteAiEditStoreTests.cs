using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// IAiEditStore (SPEC.md §6, §7.1 steps 4 and 6, §7.18 step 5) against a real temp-file database.
public sealed class SqliteAiEditStoreTests : IAsyncLifetime
{
    private const string S1 = TestKeys.Session1;
    private const string S2 = TestKeys.Session2;
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 20, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteAiEditStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteAiEditStore(database.Connections);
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
    public async Task FR02_Add_ThenList_ReturnsWhatTheAiWrote()
    {
        var added = await store.AddAsync(NewAiEdit(S1, 300, 1, TestKeys.ContentHash, AiEditSource.Live), Token);
        await store.AddAsync(NewAiEdit(S2, 0, 0, null, AiEditSource.Live), Token);

        var edit = Assert.Single((await store.ListBySessionAsync(S1, Token)).Value);

        Assert.True(added.IsSuccess);
        Assert.True(added.Value);
        Assert.Equal(
            new AiEdit(edit.Id, S1, 300, 1, "claude-sonnet-4", "src/routes/orders.ts", TestKeys.ContentHash, "let total = 0;", At, AiEditSource.Live),
            edit);
    }

    [Fact]
    public async Task Add_AWholeFileWrite_StoresNoBeforeHash()
    {
        await store.AddAsync(NewAiEdit(S1, 0, 0, null, AiEditSource.Live), Token);

        Assert.Null(Assert.Single((await store.ListBySessionAsync(S1, Token)).Value).BeforeHash);
    }

    // ARCHITECTURE.md §5 and SPEC.md §7.18: AI edits read by history import are kept apart from live ones (FR-26
    // counts only live edits).
    [Theory]
    [InlineData(AiEditSource.Live, "live")]
    [InlineData(AiEditSource.History, "history")]
    public async Task FR23_Add_StoresTheSourceWithItsDataModelName(AiEditSource source, string stored)
    {
        await store.AddAsync(NewAiEdit(S1, 0, 0, null, source), Token);

        Assert.Equal(stored, await database.ScalarAsync("SELECT source FROM ai_edits;"));
        Assert.Equal(source, Assert.Single((await store.ListBySessionAsync(S1, Token)).Value).Source);
    }

    // SPEC.md §7.1 step 4: a re-read line gives the same (session, line_offset, seq) and is skipped.
    [Fact]
    public async Task FR02_Add_TheSameSessionLineAndSeqAgain_IsSkippedAndKeepsTheFirst()
    {
        await store.AddAsync(NewAiEdit(S1, 64, 0, null, AiEditSource.Live), Token);

        var again = await store.AddAsync(NewAiEdit(S1, 64, 0, null, AiEditSource.History), Token);

        Assert.True(again.IsSuccess);
        Assert.False(again.Value);
        Assert.Equal(AiEditSource.Live, Assert.Single((await store.ListBySessionAsync(S1, Token)).Value).Source);
    }

    [Theory]
    [InlineData("not a key", null)]
    [InlineData(S1, "sha256:9f86d081")]
    [InlineData(S1, "9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08")]
    public async Task Add_AKeyOrHashThatIsNotWellFormed_IsRefused(string sessionId, string? beforeHash)
    {
        var added = await store.AddAsync(NewAiEdit(sessionId, 0, 0, beforeHash, AiEditSource.Live), Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
    }

    [Fact]
    public async Task List_ForASessionWithNoAiEdits_IsEmpty()
    {
        Assert.Empty((await store.ListBySessionAsync(S2, Token)).Value);
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewAiEdit NewAiEdit(string sessionId, long lineOffset, int seq, string? beforeHash, AiEditSource source) => new(
        sessionId,
        lineOffset,
        seq,
        database.Redact("claude-sonnet-4"),
        database.Redact("src/routes/orders.ts"),
        beforeHash,
        database.Redact("let total = 0;"),
        At,
        source);
}
