using Microsoft.Data.Sqlite;

namespace Tenet.Core.Storage;

/// <summary>Opens connections to the Tenet database; the only way stores reach SQLite (R-ARCH-4, R-PAT-4).</summary>
public interface ISqliteConnectionFactory
{
    /// <summary>Opens a new connection with WAL, a 5 s busy timeout and foreign keys on (SPEC.md §5.7).</summary>
    Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken);
}
