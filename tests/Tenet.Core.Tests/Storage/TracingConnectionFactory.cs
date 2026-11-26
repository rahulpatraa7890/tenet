using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

/// <summary>
/// Opens connections through the real factory and records every SQL statement SQLite runs on them, in order, through
/// SQLite's own trace hook, so a test can see the exact transaction statements a store issues.
/// </summary>
internal sealed class TracingConnectionFactory(ISqliteConnectionFactory inner) : ISqliteConnectionFactory
{
    private readonly ConcurrentQueue<string> statements = new();

    public IReadOnlyList<string> Statements => [.. statements];

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken) =>
        Trace(await inner.OpenAsync(cancellationToken));

    public async Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) =>
        Trace(await inner.OpenWithoutJournalChangeAsync(cancellationToken));

    public async Task<SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken) =>
        Trace(await inner.OpenImmutableAsync(cancellationToken));

    private SqliteConnection Trace(SqliteConnection connection)
    {
        SQLitePCL.raw.sqlite3_trace(connection.Handle, (_, statement) => statements.Enqueue(statement.utf8_to_string()), null);
        return connection;
    }
}
