using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Tenet.Core.Storage;

/// <summary>Opens connections to one SQLite database file; the one class that creates a <see cref="SqliteConnection"/>.</summary>
public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    /// <summary>The busy timeout of SPEC.md §5.7.</summary>
    public static readonly TimeSpan DefaultBusyTimeout = TimeSpan.FromMilliseconds(5000);

    private const string WalPragma = "PRAGMA journal_mode=WAL;";

    private readonly string connectionString;
    private readonly string immutableConnectionString;
    private readonly string connectionPragmas;
    private readonly Func<string, SqliteConnection> createConnection;

    /// <summary>Creates a factory for the database file at <paramref name="databasePath"/> with the SPEC busy timeout.</summary>
    public SqliteConnectionFactory(string databasePath)
        : this(databasePath, DefaultBusyTimeout)
    {
    }

    /// <summary>Creates a factory for the database file at <paramref name="databasePath"/>; the file is created on first open.</summary>
    public SqliteConnectionFactory(string databasePath, TimeSpan busyTimeout)
        : this(databasePath, busyTimeout, connectionString => new SqliteConnection(connectionString))
    {
    }

    /// <summary>
    /// As the public constructor, with <paramref name="createConnection"/> making each connection; tests use it to
    /// stand in for a native SQLite library that cannot be loaded.
    /// </summary>
    internal SqliteConnectionFactory(string databasePath, TimeSpan busyTimeout, Func<string, SqliteConnection> createConnection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(busyTimeout, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(createConnection);
        this.createConnection = createConnection;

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

        // immutable=1 (a URI parameter): SQLite reads only the main file, takes no lock, never reads, writes or deletes
        // a -wal, -shm or -journal file, and creates none; with read-only mode it never creates the database either.
        // A read-write open would checkpoint a hot WAL or roll back a hot journal into a planted database (T1.16 review).
        immutableConnectionString = new SqliteConnectionStringBuilder(connectionString)
        {
            DataSource = FileUri(Path.GetFullPath(databasePath)) + "?immutable=1",
            Mode = SqliteOpenMode.ReadOnly,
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
        OpenAsync(connectionString, connectionPragmas + " " + WalPragma, cancellationToken);

    /// <inheritdoc />
    public Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) =>
        OpenAsync(connectionString, connectionPragmas, cancellationToken);

    /// <inheritdoc />
    public Task<SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken) =>
        OpenAsync(immutableConnectionString, connectionPragmas, cancellationToken);

    // A file: URI (https://sqlite.org/uri.html) naming exactly fullPath. Every UTF-8 byte except the unreserved
    // characters and '/' is percent-encoded, so no character of a folder name is read as URI syntax ('#', '?', '%'), and
    // nothing already in the name that looks encoded is decoded (System.Uri turns a folder `a%41b` into `aAb` and
    // `%2E%2E` into `..`). Windows separators become '/': C:\a gives file:///C:/a, \\server\share gives file:////server/share.
    private static string FileUri(string fullPath)
    {
        var path = Path.DirectorySeparatorChar == '\\' ? fullPath.Replace('\\', '/') : fullPath;
        var uri = new StringBuilder("file://", path.Length + 16);
        if (!path.StartsWith('/'))
        {
            uri.Append('/');
        }

        foreach (var octet in Encoding.UTF8.GetBytes(path))
        {
            if (octet is (byte)'/' or (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~'
                or >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9')
            {
                uri.Append((char)octet);
            }
            else
            {
                uri.Append(CultureInfo.InvariantCulture, $"%{octet:X2}");
            }
        }

        return uri.ToString();
    }

    public static int DiagOpens; // TEMPORARY diagnostic

    private async Task<SqliteConnection> OpenAsync(string connectionString, string pragmas, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref DiagOpens);
        var connection = Create(connectionString);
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

    // The first SqliteConnection runs its type initializer, which loads the native library e_sqlite3. When that load
    // fails, every later connection rethrows the same TypeInitializationException; it is named for what it is.
    private SqliteConnection Create(string connectionString)
    {
        try
        {
            return createConnection(connectionString);
        }
        catch (TypeInitializationException exception) when (IsNativeLoadFailure(exception))
        {
            throw new SqliteLibraryUnavailableException(exception);
        }
    }

    private static bool IsNativeLoadFailure(Exception exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return true;
            }
        }

        return false;
    }
}
