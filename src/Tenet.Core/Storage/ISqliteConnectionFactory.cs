using Microsoft.Data.Sqlite;

namespace Tenet.Core.Storage;

/// <summary>Opens connections to the Tenet database; the only way stores reach SQLite (R-ARCH-4, R-PAT-4).</summary>
public interface ISqliteConnectionFactory
{
    /// <summary>Opens a new connection with WAL, the busy timeout and foreign keys on (SPEC.md §5.7).</summary>
    Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Opens a new connection with the busy timeout and foreign keys on, but leaves the journal mode as it is, so
    /// reading through it writes nothing. Used to check the schema version before any change (R-VER-5).
    /// </summary>
    Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Opens a database file that exists, read-only and immutable: SQLite reads only the main file, never touches a
    /// -wal, -shm or -journal file (a hot one is neither applied nor rolled back) and creates no file. Used by
    /// <c>tenet doctor</c>, which writes nothing (SPEC.md §7.14).
    /// </summary>
    Task<SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken);
}
