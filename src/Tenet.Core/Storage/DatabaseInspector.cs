using Microsoft.Data.Sqlite;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>What <c>tenet doctor</c> reads from the database (SPEC.md §7.14).</summary>
/// <param name="SchemaVersion">The highest migration recorded in <c>schema_version</c>; 0 when there is none.</param>
/// <param name="JournalMode">SQLite's journal mode in lower case, for example <c>wal</c>.</param>
public sealed record DatabaseState(int SchemaVersion, string JournalMode);

/// <summary>
/// Reads the schema version and journal mode of an existing database with queries only, so it never creates,
/// migrates or changes the file (SPEC.md §7.14).
/// </summary>
public sealed class DatabaseInspector(ISqliteConnectionFactory connections)
{
    private const string SchemaVersionExists =
        "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version';";

    private const string CurrentVersion = "SELECT COALESCE(MAX(version), 0) FROM schema_version;";

    private const string JournalMode = "PRAGMA journal_mode;";

    // SQLite's primary result codes (https://sqlite.org/rescode.html).
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteCantOpen = 14;

    /// <summary>
    /// The state of the database: <see cref="ErrorCode.FileNotFound"/> when it cannot be opened,
    /// <see cref="ErrorCode.DatabaseBusy"/> when another process keeps it locked, and
    /// <see cref="ErrorCode.DatabaseInvalid"/> when it is not a readable SQLite database.
    /// </summary>
    public async Task<Result<DatabaseState>> InspectAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await connections.OpenExistingAsync(cancellationToken).ConfigureAwait(false);
            var mode = (string)(await ScalarAsync(connection, JournalMode, cancellationToken).ConfigureAwait(false))!;
            var version = (long)(await ScalarAsync(connection, SchemaVersionExists, cancellationToken).ConfigureAwait(false))! == 0
                ? 0L
                : (long)(await ScalarAsync(connection, CurrentVersion, cancellationToken).ConfigureAwait(false))!;
            return Result<DatabaseState>.Success(new DatabaseState((int)Math.Min(version, int.MaxValue), mode.ToLowerInvariant()));
        }
        catch (SqliteException exception)
        {
            return Result<DatabaseState>.Failure(exception.SqliteErrorCode switch
            {
                SqliteCantOpen => new Error(ErrorCode.FileNotFound, "The database file cannot be opened."),
                SqliteBusy or SqliteLocked => new Error(ErrorCode.DatabaseBusy, "The database is locked by another process."),
                _ => new Error(ErrorCode.DatabaseInvalid, $"The database cannot be read (SQLite error {exception.SqliteErrorCode})."),
            });
        }
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}
