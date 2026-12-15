using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;

namespace Tenet.Cli.Doctor;

/// <summary>
/// Opens every connection read-only and immutable (<see cref="ISqliteConnectionFactory.OpenImmutableAsync"/>), so a store
/// read by <c>tenet doctor</c> changes no byte of the database and touches no -wal, -shm or -journal file (SPEC.md §7.14).
/// </summary>
internal sealed class ImmutableConnections(ISqliteConnectionFactory inner) : ISqliteConnectionFactory
{
    /// <inheritdoc />
    public Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken) => inner.OpenImmutableAsync(cancellationToken);

    /// <inheritdoc />
    public Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) => inner.OpenImmutableAsync(cancellationToken);

    /// <inheritdoc />
    public Task<SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken) => inner.OpenImmutableAsync(cancellationToken);
}
