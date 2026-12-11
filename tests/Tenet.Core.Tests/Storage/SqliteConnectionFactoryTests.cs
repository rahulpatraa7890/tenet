using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §5.7: every connection runs with journal_mode=WAL, busy_timeout=5000 and foreign_keys=ON (R-PERF-5).
public sealed class SqliteConnectionFactoryTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task OpenAsync_ReturnsAnOpenConnectionAndCreatesTheFile()
    {
        await using var connection = await Open();

        Assert.Equal(System.Data.ConnectionState.Open, connection.State);
        Assert.True(File.Exists(temp.DatabasePath));
    }

    [Fact]
    public async Task OpenAsync_TurnsOnWalMode()
    {
        await using var connection = await Open();

        Assert.Equal("wal", await Scalar(connection, "PRAGMA journal_mode;"));
    }

    [Fact]
    public async Task OpenAsync_SetsABusyTimeoutOfFiveSeconds()
    {
        await using var connection = await Open();

        Assert.Equal(5000L, await Scalar(connection, "PRAGMA busy_timeout;"));
    }

    [Fact]
    public async Task OpenAsync_TurnsOnForeignKeys()
    {
        await using var connection = await Open();

        Assert.Equal(1L, await Scalar(connection, "PRAGMA foreign_keys;"));
    }

    [Fact]
    public async Task OpenAsync_ForeignKeysAreEnforced()
    {
        await using var connection = await Open();
        await Scalar(connection, "CREATE TABLE parent (id INTEGER PRIMARY KEY);");
        await Scalar(connection, "CREATE TABLE child (parent_id INTEGER NOT NULL REFERENCES parent (id));");

        var error = await Assert.ThrowsAsync<SqliteException>(
            () => Scalar(connection, "INSERT INTO child (parent_id) VALUES (42);"));

        Assert.Contains("FOREIGN KEY", error.Message, StringComparison.Ordinal);
    }

    // No connection pool: once disposed, the file is released, so `tenet uninstall --purge` can delete it.
    [Fact]
    public async Task DisposedConnection_ReleasesTheFile()
    {
        await using (var connection = await Open())
        {
            await Scalar(connection, "CREATE TABLE t (id INTEGER PRIMARY KEY);");
        }

        File.Delete(temp.DatabasePath);

        Assert.False(File.Exists(temp.DatabasePath));
    }

    // Used to read the schema version before anything is written (R-VER-5), so it must not switch to WAL.
    [Fact]
    public async Task OpenWithoutJournalChangeAsync_KeepsTheJournalModeAndSetsTheRest()
    {
        await using (var setup = await Open())
        {
            await Scalar(setup, "PRAGMA journal_mode=DELETE;");
        }

        var factory = new SqliteConnectionFactory(temp.DatabasePath);
        await using var connection = await factory.OpenWithoutJournalChangeAsync(TestContext.Current.CancellationToken);

        Assert.Equal("delete", await Scalar(connection, "PRAGMA journal_mode;"));
        Assert.Equal(5000L, await Scalar(connection, "PRAGMA busy_timeout;"));
        Assert.Equal(1L, await Scalar(connection, "PRAGMA foreign_keys;"));
    }

    [Fact]
    public async Task OpenAsync_UsesTheGivenBusyTimeout()
    {
        await using var connection = await Open(TimeSpan.FromMilliseconds(250));

        Assert.Equal(250L, await Scalar(connection, "PRAGMA busy_timeout;"));
    }

    // The wait for another process's write lock is bounded by the busy timeout. Microsoft.Data.Sqlite would
    // otherwise keep retrying SQLITE_BUSY for its own command timeout (30 s by default). The 20 s ceiling leaves slow CI
    // runners room (a macOS runner took 10.8 s) while still catching that 30 s wait (owner, 2026-12-11).
    [Fact]
    public async Task Write_WhileAnotherConnectionHoldsTheWriteLock_FailsWithinTheBusyTimeout()
    {
        await using var holder = await Open();
        await Scalar(holder, "CREATE TABLE t (id INTEGER PRIMARY KEY);");
        await using var writeLock = holder.BeginTransaction(deferred: false);
        await using var writer = await Open();

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<SqliteException>(() => Scalar(writer, "INSERT INTO t (id) VALUES (1);"));
        watch.Stop();

        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task BeginTransaction_WhileAnotherConnectionHoldsTheWriteLock_FailsWithinAShortBusyTimeout()
    {
        await using var holder = await Open();
        await using var writeLock = holder.BeginTransaction(deferred: false);
        await using var writer = await Open(TimeSpan.FromMilliseconds(250));

        var watch = Stopwatch.StartNew();
        Assert.Throws<SqliteException>(() => writer.BeginTransaction(deferred: false));
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), $"Waited {watch.Elapsed}.");
    }

    // SPEC.md §5.7 (owner decision 2026-11-26, T1.13): every connection sets trusted_schema=OFF, also the one that keeps
    // the journal mode.
    [Fact]
    public async Task EveryConnection_TurnsTrustedSchemaOff()
    {
        await using var connection = await Open();
        await using var plain = await new SqliteConnectionFactory(temp.DatabasePath).OpenWithoutJournalChangeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0L, await Scalar(connection, "PRAGMA trusted_schema;"));
        Assert.Equal(0L, await Scalar(plain, "PRAGMA trusted_schema;"));
    }

    // A planted database can carry a trigger that calls a function; with trusted_schema=OFF the trigger cannot call it,
    // so the write fails instead of running it.
    [Fact]
    public async Task RSec9_APlantedTriggerThatCallsAFunction_CannotRunIt()
    {
        await using (var planter = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp.DatabasePath, Pooling = false }.ToString()))
        {
            await planter.OpenAsync(TestContext.Current.CancellationToken);
            await Execute(planter, "CREATE TABLE t (x INTEGER); CREATE TRIGGER planted AFTER INSERT ON t BEGIN SELECT marker(); END;");
        }

        await using var connection = await Open();
        var ran = 0;
        connection.CreateFunction("marker", () => ++ran);

        var refused = await Assert.ThrowsAsync<SqliteException>(() => Execute(connection, "INSERT INTO t VALUES (1);"));

        Assert.Equal(0, ran);
        Assert.Contains("unsafe use of marker()", refused.Message, StringComparison.Ordinal);
    }

    private static async Task Execute(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    // A published tenet whose native SQLite library (e_sqlite3) is missing or cannot be loaded: SqliteConnection's type
    // initializer fails. The open says which library is missing instead of a bare TypeInitializationException.
    [Theory]
    [InlineData("missing")]
    [InlineData("no-entry-point")]
    [InlineData("wrong-architecture")]
    [InlineData("nested")]
    public async Task Open_NativeSqliteLibraryCannotBeLoaded_ThrowsSqliteLibraryUnavailable(string kind)
    {
        var loadFailure = NativeLoadFailure(kind);
        var factory = FailingFactory(loadFailure);

        var error = await Assert.ThrowsAsync<SqliteLibraryUnavailableException>(() => factory.OpenAsync(TestContext.Current.CancellationToken));

        Assert.Contains("e_sqlite3", error.Message, StringComparison.Ordinal);
        Assert.Contains("beside the tenet executable", error.Message, StringComparison.Ordinal);
        Assert.Same(loadFailure, error.InnerException?.InnerException);
    }

    [Fact]
    public async Task OpenWithoutJournalChangeAndOpenImmutable_NativeSqliteLibraryMissing_ThrowSqliteLibraryUnavailable()
    {
        var factory = FailingFactory(new DllNotFoundException("e_sqlite3"));

        await Assert.ThrowsAsync<SqliteLibraryUnavailableException>(() => factory.OpenWithoutJournalChangeAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<SqliteLibraryUnavailableException>(() => factory.OpenImmutableAsync(TestContext.Current.CancellationToken));
    }

    // Any other failure of a type initializer is a bug, not a missing library: it is not renamed.
    [Fact]
    public async Task Open_OtherTypeInitializerFailure_IsNotRenamed()
    {
        var factory = FailingFactory(new InvalidOperationException());

        await Assert.ThrowsAsync<TypeInitializationException>(() => factory.OpenAsync(TestContext.Current.CancellationToken));
    }

    private SqliteConnectionFactory FailingFactory(Exception loadFailure) =>
        new(
            temp.DatabasePath,
            SqliteConnectionFactory.DefaultBusyTimeout,
            _ => throw new TypeInitializationException("Microsoft.Data.Sqlite.SqliteConnection", loadFailure));

    private static Exception NativeLoadFailure(string kind) => kind switch
    {
        "missing" => new DllNotFoundException("Unable to load DLL 'e_sqlite3'"),
        "no-entry-point" => new EntryPointNotFoundException("sqlite3_libversion_number"),
        "wrong-architecture" => new BadImageFormatException("e_sqlite3"),
        _ => new TypeInitializationException("SQLitePCL.raw", new DllNotFoundException("e_sqlite3")),
    };

    private Task<SqliteConnection> Open() =>
        new SqliteConnectionFactory(temp.DatabasePath).OpenAsync(TestContext.Current.CancellationToken);

    private Task<SqliteConnection> Open(TimeSpan busyTimeout) =>
        new SqliteConnectionFactory(temp.DatabasePath, busyTimeout).OpenAsync(TestContext.Current.CancellationToken);

    private static async Task<object?> Scalar(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
