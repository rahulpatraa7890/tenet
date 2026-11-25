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

    private Task<SqliteConnection> Open() =>
        new SqliteConnectionFactory(temp.DatabasePath).OpenAsync(TestContext.Current.CancellationToken);

    private static async Task<object?> Scalar(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
