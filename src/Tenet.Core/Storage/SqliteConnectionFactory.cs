using Microsoft.Data.Sqlite;

namespace Tenet.Core.Storage;

/// <summary>Opens connections to one SQLite database file; the one class that creates a <see cref="SqliteConnection"/>.</summary>
public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    // busy_timeout first, so switching to WAL waits for another process's lock instead of failing at once.
    private const string ConnectionPragmas = "PRAGMA busy_timeout=5000; PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";

    private readonly string connectionString;

    /// <summary>Creates a factory for the database file at <paramref name="databasePath"/>; the file is created on first open.</summary>
    public SqliteConnectionFactory(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        // No pooling: Tenet runs as short processes, and a pooled connection would keep the file open after use,
        // which blocks deleting it (tenet uninstall --purge) on Windows.
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    /// <inheritdoc />
    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = ConnectionPragmas;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
