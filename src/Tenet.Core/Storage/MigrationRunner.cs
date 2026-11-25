using System.Globalization;
using Microsoft.Data.Sqlite;
using Tenet.Core.Results;
using Tenet.Core.Time;

namespace Tenet.Core.Storage;

/// <summary>Moves the database forward through numbered migrations, tracked in <c>schema_version</c> (SPEC.md §5.7).</summary>
public sealed class MigrationRunner
{
    private const string CreateSchemaVersion =
        "CREATE TABLE IF NOT EXISTS schema_version (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL);";

    private const string SchemaVersionExists =
        "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version';";

    private const string CurrentVersion = "SELECT COALESCE(MAX(version), 0) FROM schema_version;";

    private const string RecordVersion = "INSERT INTO schema_version (version, applied_at) VALUES ($version, $applied_at);";

    private readonly ISqliteConnectionFactory connections;
    private readonly IClock clock;
    private readonly Migration[] migrations;

    /// <summary>Creates a runner for <paramref name="migrations"/>, which must be numbered 1 to n with no gap.</summary>
    public MigrationRunner(ISqliteConnectionFactory connections, IClock clock, IReadOnlyList<Migration> migrations)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(migrations);

        this.connections = connections;
        this.clock = clock;
        this.migrations = [.. migrations.OrderBy(m => m.Version)];

        for (var i = 0; i < this.migrations.Length; i++)
        {
            if (this.migrations[i].Version != i + 1)
            {
                throw new ArgumentException(
                    $"Migrations must be numbered 1 to {this.migrations.Length} with no gap or repeat; found {this.migrations[i].Version} at position {i + 1}.",
                    nameof(migrations));
            }
        }
    }

    private int LatestVersion => migrations.Length;

    /// <summary>
    /// Applies every migration newer than the database, each in its own short transaction. Fails, changing nothing,
    /// when the database is newer than the newest migration this Tenet knows (R-VER-5).
    /// </summary>
    public async Task<Result> MigrateAsync(CancellationToken cancellationToken)
    {
        // Checked on a connection that does not switch the journal mode, before anything is written, so a newer
        // database is never touched.
        var startVersion = await ReadStartVersionAsync(cancellationToken).ConfigureAwait(false);
        if (startVersion > LatestVersion)
        {
            return Result.Failure(NewerDatabase(startVersion));
        }

        await using var connection = await connections.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, null, CreateSchemaVersion, cancellationToken).ConfigureAwait(false);

        foreach (var migration in migrations.Where(m => m.Version > startVersion))
        {
            var applied = await ApplyAsync(connection, migration, cancellationToken).ConfigureAwait(false);
            if (!applied.IsSuccess)
            {
                return applied;
            }
        }

        return Result.Success();
    }

    private async Task<int> ReadStartVersionAsync(CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenWithoutJournalChangeAsync(cancellationToken).ConfigureAwait(false);
        return await ReadVersionAsync(connection, null, cancellationToken).ConfigureAwait(false);
    }

    // BEGIN IMMEDIATE takes the write lock first; the version is then re-read, so a migration another process
    // applied meanwhile is skipped rather than run twice, and a newer Tenet that migrated meanwhile stops this one.
    private async Task<Result> ApplyAsync(SqliteConnection connection, Migration migration, CancellationToken cancellationToken)
    {
        await using var transaction = connection.BeginTransaction(deferred: false);

        var currentVersion = await ReadVersionAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (currentVersion > LatestVersion)
        {
            return Result.Failure(NewerDatabase(currentVersion));
        }

        if (currentVersion >= migration.Version)
        {
            return Result.Success();
        }

        await ExecuteAsync(connection, transaction, migration.Sql, cancellationToken).ConfigureAwait(false);

        await using var record = connection.CreateCommand();
        record.Transaction = transaction;
        record.CommandText = RecordVersion;
        record.Parameters.AddWithValue("$version", migration.Version);
        record.Parameters.AddWithValue("$applied_at", clock.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private static async Task<int> ReadVersionAsync(
        SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        if (await ScalarAsync(connection, transaction, SchemaVersionExists, cancellationToken).ConfigureAwait(false) == 0)
        {
            return 0;
        }

        return (int)await ScalarAsync(connection, transaction, CurrentVersion, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<long> ScalarAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private Error NewerDatabase(int databaseVersion) => new(
        ErrorCode.DatabaseNewerThanTenet,
        FormattableString.Invariant(
            $"The database is at schema version {databaseVersion}, but this Tenet knows only up to version {LatestVersion}. It was written by a newer Tenet; install that version or newer. The database was not changed."));
}
