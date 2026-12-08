using Microsoft.Data.Sqlite;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>What <c>tenet doctor</c> reads from the database (SPEC.md §7.14).</summary>
/// <param name="SchemaVersion">The highest migration recorded in <c>schema_version</c>; 0 when there is none.</param>
/// <param name="WalMode">True when the database file is in WAL mode.</param>
public sealed record DatabaseState(int SchemaVersion, bool WalMode);

/// <summary>
/// Reads the schema version and the journal mode of the database without changing any byte (SPEC.md §7.14). The mode
/// comes from the file header; the version from a read-only, immutable connection that never applies a WAL or rolls
/// back a journal, even when a repository planted a database "not closed cleanly" (T1.16 security review).
/// </summary>
/// <param name="databasePath">The database file, for its header.</param>
/// <param name="connections">Opens it immutable (<see cref="ISqliteConnectionFactory.OpenImmutableAsync"/>).</param>
public sealed class DatabaseInspector(string databasePath, ISqliteConnectionFactory connections)
{
    private const string SchemaVersionExists =
        "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version';";

    private const string CurrentVersion = "SELECT COALESCE(MAX(version), 0) FROM schema_version;";

    // The SQLite file header (https://sqlite.org/fileformat.html#the_database_header): a 16-byte magic string; byte 18
    // is the file format write version and byte 19 the read version, both 2 in WAL mode.
    private const int HeaderLength = 100;
    private const int WriteVersionOffset = 18;
    private const int ReadVersionOffset = 19;
    private const byte WalVersion = 2;

    // SQLite's primary result codes (https://sqlite.org/rescode.html).
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteCantOpen = 14;

    private static ReadOnlySpan<byte> Magic => "SQLite format 3\0"u8;

    /// <summary>
    /// The state of the database: <see cref="ErrorCode.FileNotFound"/> when there is no file,
    /// <see cref="ErrorCode.DatabaseBusy"/> when it is locked, and <see cref="ErrorCode.DatabaseInvalid"/> when it is not
    /// a readable SQLite database.
    /// </summary>
    public async Task<Result<DatabaseState>> InspectAsync(CancellationToken cancellationToken)
    {
        var header = await ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
        if (!header.IsSuccess)
        {
            return Result<DatabaseState>.Failure(header.Error);
        }

        var walMode = header.Value[WriteVersionOffset] == WalVersion && header.Value[ReadVersionOffset] == WalVersion;
        try
        {
            await using var connection = await connections.OpenImmutableAsync(cancellationToken).ConfigureAwait(false);
            var version = (long)(await ScalarAsync(connection, SchemaVersionExists, cancellationToken).ConfigureAwait(false))! == 0
                ? 0L
                : (long)(await ScalarAsync(connection, CurrentVersion, cancellationToken).ConfigureAwait(false))!;
            return Result<DatabaseState>.Success(new DatabaseState((int)Math.Clamp(version, 0, int.MaxValue), walMode));
        }
        catch (SqliteException exception)
        {
            return Result<DatabaseState>.Failure(exception.SqliteErrorCode switch
            {
                SqliteCantOpen => new Error(ErrorCode.FileNotFound, "The database file cannot be opened."),
                SqliteBusy or SqliteLocked => new Error(ErrorCode.DatabaseBusy, "The database is locked by another process."),
                _ => Invalid($"SQLite error {exception.SqliteErrorCode}"),
            });
        }
        catch (InvalidCastException)
        {
            return Result<DatabaseState>.Failure(Invalid("its schema_version table holds something other than numbers"));
        }
    }

    // The first 100 bytes, read with sharing so another Tenet process is not disturbed; a shorter file is no database.
    private async Task<Result<byte[]>> ReadHeaderAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(databasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[HeaderLength];
            var total = 0;
            int read;
            while (total < HeaderLength && (read = await stream.ReadAsync(header.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
            }

            return total == HeaderLength && header.AsSpan().StartsWith(Magic)
                ? Result<byte[]>.Success(header)
                : Result<byte[]>.Failure(Invalid("it has no SQLite header"));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return Result<byte[]>.Failure(new Error(ErrorCode.FileNotFound, "There is no database file."));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<byte[]>.Failure(new Error(ErrorCode.FileWriteFailed, "The database file cannot be read: " + exception.Message));
        }
    }

    private static Error Invalid(string reason) => new(ErrorCode.DatabaseInvalid, $"The database cannot be read ({reason}).");

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}
