using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §6 (IRedactor row): read methods, like writes, return DatabaseBusy for a locked database rather than
// throwing. In WAL mode a writer never blocks a reader, so the lock that matters is at connection open: another
// process has the database in rollback-journal mode with an exclusive lock, and the store's switch to WAL (the
// journal_mode pragma of every connection) cannot get the lock.
public sealed class StoreReadBusyTests : IAsyncLifetime
{
    private static readonly TimeSpan HookBusyTimeout = TimeSpan.FromMilliseconds(250);

    private StoreDatabase database = null!;
    private SqliteConnection holder = null!;
    private ISqliteConnectionFactory shortWait = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        holder = await database.Connections.OpenWithoutJournalChangeAsync(Token);
        await ExecuteAsync(holder, "PRAGMA journal_mode=DELETE;");
        await ExecuteAsync(holder, "BEGIN EXCLUSIVE;");
        shortWait = new SqliteConnectionFactory(database.DatabasePath, HookBusyTimeout);
    }

    public async ValueTask DisposeAsync()
    {
        await ExecuteAsync(holder, "ROLLBACK;");
        await holder.DisposeAsync();
        database.Dispose();
    }

    [Fact]
    public async Task SessionStore_Get_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteSessionStore(shortWait).GetAsync(TestKeys.Session1, Token));

    [Fact]
    public async Task EventStore_List_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteEventStore(shortWait).ListBySessionAsync(TestKeys.Session1, Token));

    [Fact]
    public async Task AiEditStore_List_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteAiEditStore(shortWait).ListBySessionAsync(TestKeys.Session1, Token));

    [Fact]
    public async Task AiEditStore_ListNewestByFile_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteAiEditStore(shortWait).ListNewestByFileAsync("src/a.ts", 200, Token));

    [Fact]
    public async Task FR26_ModelBreakStore_ListByDay_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteModelProfileStore(shortWait).ListByDayAsync(DateTimeOffset.UnixEpoch.AddDays(60), 30, Token));

    [Fact]
    public async Task FR26_ModelEditCountStore_ListLive_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteModelEditCountStore(shortWait).ListLiveAsync(DateTimeOffset.UnixEpoch.AddDays(60), 30, Token));

    [Fact]
    public async Task CommitStore_Get_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteCommitStore(shortWait).GetAsync(TestKeys.Sha, Token));

    [Fact]
    public async Task CommitStore_GetCount_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteCommitStore(shortWait).GetCountAsync(Token));

    [Fact]
    public async Task HandoffStore_ListUpdatedSince_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteHandoffStore(shortWait).ListUpdatedSinceAsync(DateTimeOffset.UnixEpoch, Token));

    [Fact]
    public async Task HandoffStore_ListEditedFiles_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteHandoffStore(shortWait).ListEditedFilesAsync(TestKeys.Session1, Token));

    [Fact]
    public async Task SessionStore_ListWithTranscript_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteSessionStore(shortWait).ListWithTranscriptAsync(Token));

    [Fact]
    public async Task CorrectionStore_Get_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteCorrectionStore(shortWait).GetAsync(EvidenceRef.ForChat(TestKeys.Session1, 0, 0), Token));

    [Fact]
    public async Task CorrectionStore_ListUnclustered_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteCorrectionStore(shortWait).ListUnclusteredAsync(Token));

    [Fact]
    public async Task CorrectionStore_ListByCluster_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteCorrectionStore(shortWait).ListByClusterAsync(1, Token));

    [Fact]
    public async Task ClusterStore_Get_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteClusterStore(shortWait).GetAsync(1, Token));

    [Fact]
    public async Task ClusterStore_ListForClustering_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteClusterStore(shortWait).ListForClusteringAsync(database.Redact("typescript"), Token));

    [Fact]
    public async Task RuleCandidateStore_Get_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteRuleCandidateStore(shortWait).GetAsync(1, Token));

    [Fact]
    public async Task RuleCandidateStore_ListProposed_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteRuleCandidateStore(shortWait).ListProposedAsync(Token));

    [Fact]
    public async Task LlmResultStore_Get_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteLlmResultStore(shortWait).GetAsync(new LlmResultKey("C1", new string('a', 64), "m", new string('b', 64)), Token));

    [Fact]
    public async Task ModelProfileStore_List_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteModelProfileStore(shortWait).ListAsync(DateTimeOffset.UnixEpoch.AddYears(56), 30, Token));

    private static CancellationToken Token => StoreDatabase.Token;

    private static void AssertBusy<T>(Result<T> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseBusy, result.Error.Code);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Token);
    }
}
