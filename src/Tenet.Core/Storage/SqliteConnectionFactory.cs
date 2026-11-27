using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Tenet.Core.Storage;

/// <summary>Opens connections to one SQLite database file; the one class that creates a <see cref="SqliteConnection"/>.</summary>
public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    /// <summary>The busy timeout of SPEC.md §5.7.</summary>
    public static readonly TimeSpan DefaultBusyTimeout = TimeSpan.FromMilliseconds(5000);

    private const string WalPragma = "PRAGMA journal_mode=WAL;";

    private readonly string connectionString;
    private readonly string connectionPragmas;

    /// <summary>Creates a factory for the database file at <paramref name="databasePath"/> with the SPEC busy timeout.</summary>
    public SqliteConnectionFactory(string databasePath)
        : this(databasePath, DefaultBusyTimeout)
    {
    }

    /// <summary>Creates a factory for the database file at <paramref name="databasePath"/>; the file is created on first open.</summary>
    public SqliteConnectionFactory(string databasePath, TimeSpan busyTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(busyTimeout, TimeSpan.Zero);

        // No pooling: Tenet runs as short processes, and a pooled connection would keep the file open after use,
        // which blocks deleting it (tenet uninstall --purge) on Windows.
        // DefaultTimeout: Microsoft.Data.Sqlite retries a busy database until this many seconds have passed (30 by
        // default, and 0 would mean forever), each retry waiting busy_timeout again. Setting it to the busy timeout
        // rounded up to whole seconds bounds the total wait at roughly the busy timeout plus that rounded value
        // (measured: 250 ms gives about 1.5 s, 1,500 ms about 3.8 s, 5,000 ms about 6 s). Cancellation is not
        // observed during the wait. DefaultTimeout does not limit how long a statement may run.
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = Math.Max(1, (int)Math.Ceiling(busyTimeout.TotalSeconds)),
        }.ToString();

        // trusted_schema=OFF (SPEC.md §5.7, owner decision 2026-11-26): a trigger or view in a database a repository
        // planted cannot call functions that are not marked innocuous.
        connectionPragmas = string.Create(
            CultureInfo.InvariantCulture,
            $"PRAGMA busy_timeout={(long)busyTimeout.TotalMilliseconds}; PRAGMA foreign_keys=ON; PRAGMA trusted_schema=OFF;");
    }

    /// <inheritdoc />
    // busy_timeout is set before the WAL switch, so the switch waits for another process's lock.
    public Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken) =>
        OpenAsync(connectionPragmas + " " + WalPragma, cancellationToken);

    /// <inheritdoc />
    public Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) =>
        OpenAsync(connectionPragmas, cancellationToken);

    private async Task<SqliteConnection> OpenAsync(string pragmas, CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = pragmas;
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
