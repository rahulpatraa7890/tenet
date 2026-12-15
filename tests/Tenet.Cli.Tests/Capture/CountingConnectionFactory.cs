using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// Opens connections through the real factory and counts the work SQLite does on them, through SQLite's own progress
/// hook: it is called once per <see cref="InstructionsPerCall"/> virtual machine steps. The count depends only on the
/// SQLite build, the data and the query plan, never on the machine's speed or load, so a test can compare the work of
/// two queries without a clock.
/// </summary>
internal sealed class CountingConnectionFactory : ISqliteConnectionFactory
{
    public const int InstructionsPerCall = 1000;

    private readonly ISqliteConnectionFactory inner;

    // Held here so the delegate SQLite calls back into lives as long as the factory.
    private readonly SQLitePCL.delegate_progress progress;
    private long calls;

    public CountingConnectionFactory(ISqliteConnectionFactory inner)
    {
        this.inner = inner;
        progress = _ =>
        {
            Interlocked.Increment(ref calls);
            return 0; // 0 lets the statement go on.
        };
    }

    /// <summary>The progress calls so far: SQLite's virtual machine steps divided by <see cref="InstructionsPerCall"/>.</summary>
    public long Calls => Interlocked.Read(ref calls);

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken) =>
        Count(await inner.OpenAsync(cancellationToken));

    public async Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) =>
        Count(await inner.OpenWithoutJournalChangeAsync(cancellationToken));

    public async Task<SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken) =>
        Count(await inner.OpenImmutableAsync(cancellationToken));

    private SqliteConnection Count(SqliteConnection connection)
    {
        SQLitePCL.raw.sqlite3_progress_handler(connection.Handle, InstructionsPerCall, progress, null);
        return connection;
    }
}
