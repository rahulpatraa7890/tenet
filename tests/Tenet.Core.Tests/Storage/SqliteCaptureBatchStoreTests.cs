using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// ICaptureBatchStore (SPEC.md §6, §7.1 steps 4, 6 and 7; owner decision 2026-11-25): one ingest batch, its events,
// AI edits and the session's new read offset, saved in one short BEGIN IMMEDIATE transaction or not at all.
public sealed class SqliteCaptureBatchStoreTests : IAsyncLifetime
{
    private const string S1 = TestKeys.Session1;
    private static readonly DateTimeOffset At = new(2026, 11, 25, 11, 0, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteCaptureBatchStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteCaptureBatchStore(database.Connections);
        Assert.True((await new SqliteSessionStore(database.Connections).AddAsync(
            new NewSession(S1, AiTool.ClaudeCode, database.Redact("m"), null, At), Token)).IsSuccess);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR01_Save_StoresTheEventsAndAiEdits_AndAdvancesTheReadOffset()
    {
        var saved = await store.SaveAsync(Batch(0, 300, [Event(0, 0), Event(120, 0), Event(120, 1)], [AiEdit(120, 1)]), Token);

        Assert.True(saved.IsSuccess);
        Assert.True(saved.Value);
        Assert.Equal(300L, await ReadOffsetAsync());
        var events = (await new SqliteEventStore(database.Connections).ListBySessionAsync(S1, Token)).Value;
        Assert.Equal([(0L, 0), (120L, 0), (120L, 1)], events.Select(e => (e.LineOffset, e.Seq)));
        var edit = Assert.Single((await new SqliteAiEditStore(database.Connections).ListBySessionAsync(S1, Token)).Value);
        Assert.Equal(
            new AiEdit(edit.Id, S1, 120, 1, "m", "src/a.ts", TestKeys.ContentHash, "let x = 1;", At, AiEditSource.Live),
            edit);
    }

    [Fact]
    public async Task FR01_Save_WithNothingButANewOffset_AdvancesTheReadOffset()
    {
        Assert.True((await store.SaveAsync(Batch(0, 50, [], []), Token)).Value);

        Assert.Equal(50L, await ReadOffsetAsync());
    }

    // Reviewer note carried to T1.8: two hooks of one session that read from the same offset must not both store. The
    // second finds the offset moved (compare-and-set), rolls back and stores nothing, not even lines the first lacked.
    [Fact]
    public async Task FR01_Save_WhenTheReadOffsetHasMoved_StoresNothing_AndReturnsFalse()
    {
        Assert.True((await store.SaveAsync(Batch(0, 100, [Event(0, 0)], []), Token)).Value);

        var second = await store.SaveAsync(Batch(0, 600, [Event(0, 0), Event(500, 0)], [AiEdit(500, 0)]), Token);

        Assert.True(second.IsSuccess);
        Assert.False(second.Value);
        Assert.Equal(100L, await ReadOffsetAsync());
        Assert.Equal(1L, await CountAsync("events"));
        Assert.Equal(0L, await CountAsync("ai_edits"));
    }

    [Fact]
    public async Task Save_ForASessionThatIsNotStored_StoresNothing_AndReturnsFalse()
    {
        var saved = await store.SaveAsync(
            new CaptureBatch(TestKeys.Session2, 0, 10, [Event(0, 0) with { SessionId = TestKeys.Session2 }], []), Token);

        Assert.True(saved.IsSuccess);
        Assert.False(saved.Value);
        Assert.Equal(0L, await CountAsync("events"));
    }

    // SPEC.md §7.1 step 4: a replaced transcript is read again from 0; lines already stored are skipped, not doubled.
    [Fact]
    public async Task FR01_Save_AfterARestartAtZero_SkipsLinesAlreadyStored_AndMovesTheOffsetBack()
    {
        Assert.True((await store.SaveAsync(Batch(0, 300, [Event(0, 0), Event(120, 0)], [AiEdit(120, 0)]), Token)).Value);

        var again = await store.SaveAsync(Batch(300, 200, [Event(0, 0), Event(120, 0)], [AiEdit(120, 0)]), Token);

        Assert.True(again.Value);
        Assert.Equal(200L, await ReadOffsetAsync());
        Assert.Equal(2L, await CountAsync("events"));
        Assert.Equal(1L, await CountAsync("ai_edits"));
    }

    // A statement that fails inside the batch leaves the database as it was: no event, no edit, no new offset.
    [Fact]
    public async Task Save_WhenAnInsertFails_WritesNothingAtAll()
    {
        await Assert.ThrowsAsync<SqliteException>(
            () => store.SaveAsync(Batch(0, 300, [Event(0, 0), Event(120, -1)], [AiEdit(0, 0)]), Token));

        Assert.Equal(0L, await ReadOffsetAsync());
        Assert.Equal(0L, await CountAsync("events"));
        Assert.Equal(0L, await CountAsync("ai_edits"));
    }

    [Theory]
    [InlineData("not-a-session-id!", null)]
    [InlineData(S1, "ABCDEF")]
    public async Task Save_WithAKeyNotInItsForm_ReturnsKeyFormatInvalid_AndStoresNothing(string sessionId, string? beforeHash)
    {
        var batch = new CaptureBatch(
            sessionId, 0, 10, [Event(0, 0) with { SessionId = sessionId }], [AiEdit(0, 0) with { SessionId = sessionId, BeforeHash = beforeHash }]);

        var saved = await store.SaveAsync(batch, Token);

        Assert.False(saved.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, saved.Error.Code);
        Assert.DoesNotContain(sessionId == S1 ? "ABCDEF" : sessionId, saved.Error.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await ReadOffsetAsync());
        Assert.Equal(0L, await CountAsync("events"));
    }

    [Fact]
    public async Task Save_WithARecordOfAnotherSession_IsABug()
    {
        var batch = Batch(0, 10, [Event(0, 0) with { SessionId = TestKeys.Session2 }], []);

        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(batch, Token));
    }

    // SPEC.md §5.7: the batch takes the write lock before its first statement (BEGIN IMMEDIATE), so it never starts on
    // a read snapshot that another writer can make stale part-way through.
    [Fact]
    public async Task Save_StartsItsTransactionWithBeginImmediate()
    {
        var traced = new TracingConnectionFactory(database.Connections);

        Assert.True((await new SqliteCaptureBatchStore(traced).SaveAsync(Batch(0, 10, [Event(0, 0)], []), Token)).Value);

        Assert.Equal("BEGIN IMMEDIATE", traced.Statements.Select(Normalise).First(s => !s.StartsWith("PRAGMA", StringComparison.Ordinal)));
        Assert.Equal("COMMIT", Normalise(traced.Statements[^1]));
    }

    // In WAL mode a reader holding an open snapshot never makes a batch fail, wholly or part-way.
    [Fact]
    public async Task Save_WhileAnotherConnectionHoldsAReadSnapshot_Succeeds()
    {
        await using var reader = await database.Connections.OpenAsync(Token);
        await using var snapshot = reader.BeginTransaction(deferred: true);
        await using (var read = reader.CreateCommand())
        {
            read.Transaction = snapshot;
            read.CommandText = "SELECT read_offset FROM sessions;";
            Assert.Equal(0L, await read.ExecuteScalarAsync(Token));
        }

        var saved = await store.SaveAsync(Batch(0, 300, [Event(0, 0), Event(120, 0)], [AiEdit(120, 0)]), Token);

        Assert.True(saved.Value);
        Assert.Equal(300L, await ReadOffsetAsync());
    }

    // SPEC.md §6: a database another process keeps locked past the hook busy timeout is DatabaseBusy, and nothing of
    // the batch is written.
    [Fact]
    public async Task Save_WhileAnotherProcessHoldsTheWriteLock_ReturnsDatabaseBusy_AndWritesNothing()
    {
        var shortWait = new SqliteConnectionFactory(database.DatabasePath, TimeSpan.FromMilliseconds(250));
        Result<bool> saved;
        await using (var holder = await database.Connections.OpenAsync(Token))
        await using (holder.BeginTransaction(deferred: false))
        {
            saved = await new SqliteCaptureBatchStore(shortWait).SaveAsync(Batch(0, 300, [Event(0, 0)], [AiEdit(0, 0)]), Token);
        }

        Assert.False(saved.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseBusy, saved.Error.Code);
        Assert.Equal(0L, await ReadOffsetAsync());
        Assert.Equal(0L, await CountAsync("events"));
        Assert.Equal(0L, await CountAsync("ai_edits"));
    }

    // Two hooks of one session ingesting the same lines at the same time: exactly one batch is stored.
    [Fact]
    public async Task FR01_TwoParallelSaves_FromTheSameOffset_StoreTheLinesOnce()
    {
        var batch = Batch(0, 300, [Event(0, 0), Event(120, 0)], [AiEdit(120, 0)]);
        var other = new SqliteCaptureBatchStore(database.Connections);

        var results = await Task.WhenAll(
            Task.Run(() => store.SaveAsync(batch, Token), Token),
            Task.Run(() => other.SaveAsync(batch with { NextReadOffset = 250 }, Token), Token));

        Assert.Single(results, result => result.Value);
        Assert.Contains(await ReadOffsetAsync(), new long[] { 300, 250 });
        Assert.Equal(2L, await CountAsync("events"));
        Assert.Equal(1L, await CountAsync("ai_edits"));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private static string Normalise(string sql) => sql.Trim().TrimEnd(';').Trim();

    private static CaptureBatch Batch(long readOffset, long nextReadOffset, IReadOnlyList<NewEvent> events, IReadOnlyList<NewAiEdit> aiEdits) =>
        new(S1, readOffset, nextReadOffset, events, aiEdits);

    private NewEvent Event(long lineOffset, int seq) =>
        new(S1, lineOffset, seq, At, EventKind.UserMessage, null, database.Redact("{\"text\":\"use let\"}"));

    private NewAiEdit AiEdit(long lineOffset, int seq) => new(
        S1, lineOffset, seq, database.Redact("m"), database.Redact("src/a.ts"), TestKeys.ContentHash,
        database.Redact("let x = 1;"), At, AiEditSource.Live);

    private async Task<long> ReadOffsetAsync() =>
        (long)(await database.ScalarAsync($"SELECT read_offset FROM sessions WHERE id = '{S1}';"))!;

    private async Task<long> CountAsync(string table) =>
        (long)(await database.ScalarAsync($"SELECT count(*) FROM {table};"))!;
}
