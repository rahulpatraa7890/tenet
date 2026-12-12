using System.Globalization;
using Microsoft.Data.Sqlite;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §5.7 and R-VER-5: numbered migrations, applied in order, tracked in schema_version (version, applied_at);
// the database only moves forward, and a database newer than this Tenet is left untouched.
public sealed class MigrationRunnerTests : IDisposable
{
    private static readonly DateTimeOffset FirstRun = new(2026, 11, 25, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SecondRun = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);

    // Not idempotent on purpose: applying a migration twice throws, so a double application cannot pass unseen.
    private static readonly Migration CreateNotes =
        new(1, "create_notes", "CREATE TABLE notes (id INTEGER PRIMARY KEY, text TEXT NOT NULL);");

    private static readonly Migration AddFirstNote =
        new(2, "add_first_note", "INSERT INTO notes (id, text) VALUES (1, 'first');");

    private static readonly Migration CreateTags =
        new(3, "create_tags", "CREATE TABLE tags (note_id INTEGER NOT NULL REFERENCES notes (id), tag TEXT NOT NULL);");

    private readonly TempDatabaseFolder temp = new();
    private readonly FakeClock clock = new(FirstRun);

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task FreshDatabase_AppliesEveryMigrationAndRecordsIt()
    {
        var result = await Runner(CreateNotes, AddFirstNote).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([1L, 2L], await AppliedVersions());
        Assert.Equal(1L, await Scalar("SELECT COUNT(*) FROM notes;"));
    }

    [Fact]
    public async Task FreshDatabase_WithNoMigrations_CreatesAnEmptySchemaVersionTable()
    {
        var result = await Runner().MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(await AppliedVersions());
    }

    [Fact]
    public async Task MigrationsSuppliedOutOfOrder_AreAppliedInVersionOrder()
    {
        // Migration 2 inserts into the table migration 1 creates, so the wrong order fails.
        var result = await Runner(AddFirstNote, CreateNotes).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([1L, 2L], await AppliedVersions());
    }

    [Fact]
    public async Task AppliedAt_ComesFromTheClockInUtc()
    {
        await Runner(CreateNotes).MigrateAsync(Token);

        Assert.Equal(Iso(FirstRun), await Scalar("SELECT applied_at FROM schema_version WHERE version = 1;"));
    }

    [Fact]
    public async Task CurrentDatabase_AppliesNothingTheSecondTime()
    {
        await Runner(CreateNotes, AddFirstNote).MigrateAsync(Token);
        clock.UtcNow = SecondRun;

        var result = await Runner(CreateNotes, AddFirstNote).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([1L, 2L], await AppliedVersions());
        Assert.Equal(1L, await Scalar("SELECT COUNT(*) FROM notes;"));
        Assert.Equal(Iso(FirstRun), await Scalar("SELECT MAX(applied_at) FROM schema_version;"));
    }

    // S-5: the migration-from-previous-version test.
    [Fact]
    public async Task OlderDatabase_AppliesOnlyTheNewMigrations()
    {
        await Runner(CreateNotes).MigrateAsync(Token);
        clock.UtcNow = SecondRun;

        var result = await Runner(CreateNotes, AddFirstNote, CreateTags).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([1L, 2L, 3L], await AppliedVersions());
        Assert.Equal(Iso(FirstRun), await Scalar("SELECT applied_at FROM schema_version WHERE version = 1;"));
        Assert.Equal(Iso(SecondRun), await Scalar("SELECT applied_at FROM schema_version WHERE version = 3;"));
    }

    [Fact]
    public async Task NewerDatabase_FailsWithAClearMessage()
    {
        await Runner(CreateNotes, AddFirstNote, CreateTags).MigrateAsync(Token);

        var result = await Runner(CreateNotes).MigrateAsync(Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseNewerThanTenet, result.Error.Code);
        Assert.Contains("version 3", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("version 1", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("not changed", result.Error.Message, StringComparison.Ordinal);
    }

    // Built in rollback-journal mode, so even switching it to WAL would be a visible change (header bytes 18-19).
    [Fact]
    public async Task NewerDatabase_IsNotChanged()
    {
        await Runner(CreateNotes, AddFirstNote, CreateTags).MigrateAsync(Token);
        await Scalar("PRAGMA journal_mode=DELETE;");
        var before = await File.ReadAllBytesAsync(temp.DatabasePath, Token);
        Assert.Equal([1, 1], before[18..20]);

        var olderSecond = new Migration(2, "older_second", "CREATE TABLE older (id INTEGER PRIMARY KEY);");
        var result = await Runner(CreateNotes, olderSecond).MigrateAsync(Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(before, await File.ReadAllBytesAsync(temp.DatabasePath, Token));
    }

    // An older Tenet reads version 0, then a newer Tenet migrates the database past it before the older one gets
    // the write lock: the older one must stop, not report success over a database it does not understand.
    [Fact]
    public async Task NewerTenetMigratingMeanwhile_FailsAsNewerDatabase()
    {
        var newer = Runner(CreateNotes, AddFirstNote, CreateTags);
        var factory = new BeforeOpenConnectionFactory(
            new SqliteConnectionFactory(temp.DatabasePath), () => newer.MigrateAsync(Token));

        var result = await new MigrationRunner(factory, clock, [CreateNotes]).MigrateAsync(Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseNewerThanTenet, result.Error.Code);
        Assert.Equal([1L, 2L, 3L], await AppliedVersions());
    }

    // One transaction for the whole run (owner decision 2026-12-12, DECISIONS G1-f): a failing migration rolls back
    // every migration of that run, so the database keeps the version it had before the run.
    [Fact]
    public async Task FailingMigration_RollsBackTheWholeRunAndKeepsTheVersionFromBefore()
    {
        await Runner(CreateNotes).MigrateAsync(Token);
        var broken = new Migration(3, "broken", "CREATE TABLE half (id INTEGER); INSERT INTO missing VALUES (1);");

        await Assert.ThrowsAsync<SqliteException>(() => Runner(CreateNotes, AddFirstNote, broken).MigrateAsync(Token));

        Assert.Equal([1L], await AppliedVersions());
        Assert.Equal(0L, await Scalar("SELECT COUNT(*) FROM notes;"));
        Assert.Equal(0L, await Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name = 'half';"));
    }

    [Fact]
    public async Task FailingMigration_OnAFreshDatabase_LeavesNoSchemaVersion()
    {
        var broken = new Migration(2, "broken", "INSERT INTO missing VALUES (1);");

        await Assert.ThrowsAsync<SqliteException>(() => Runner(CreateNotes, broken).MigrateAsync(Token));

        Assert.Equal(0L, await Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name IN ('schema_version', 'notes');"));
    }

    // The first hook call in a fresh repository creates the database inside the hook's time budget (SPEC.md §3.3), so
    // schema_version and every migration are written with a single commit, not one per migration (DECISIONS G1-f).
    [Fact]
    public async Task FreshDatabase_IsMigratedInOneTransaction()
    {
        var traced = new TracingConnectionFactory(new SqliteConnectionFactory(temp.DatabasePath));

        var result = await new MigrationRunner(traced, clock, [CreateNotes, AddFirstNote, CreateTags]).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        var statements = traced.Statements.Select(Normalise).ToList();
        Assert.Equal(["BEGIN IMMEDIATE", "COMMIT"], statements.Where(IsTransactionControl));
        var begin = statements.IndexOf("BEGIN IMMEDIATE");
        var commit = statements.IndexOf("COMMIT");
        Assert.All(
            statements.Select((sql, index) => (sql, index)).Where(s => IsWrite(s.sql)),
            s => Assert.InRange(s.index, begin + 1, commit - 1));
        Assert.Equal([1L, 2L, 3L], await AppliedVersions());
    }

    // Hooks, the CLI and parallel sessions may start at the same moment (ARCHITECTURE.md §5, concurrency). Both
    // runners read version 0 together; the first then holds the write lock inside migration 1 long enough that the
    // second must wait for it, and must find migration 1 already applied once it gets the lock.
    [Fact]
    public async Task ParallelRunners_ApplyEachMigrationOnce()
    {
        const int Runners = 2;
        using var bothOpen = new Barrier(Runners);
        var factory = new RendezvousConnectionFactory(new SqliteConnectionFactory(temp.DatabasePath), bothOpen);
        var slowCreateNotes = CreateNotes with { Sql = CreateNotes.Sql + " SELECT hold_write_lock();" };

        var runs = Enumerable.Range(0, Runners).Select(_ => Task.Run(
            () => new MigrationRunner(factory, clock, [slowCreateNotes, AddFirstNote, CreateTags]).MigrateAsync(Token),
            Token));
        var results = await Task.WhenAll(runs);

        Assert.All(results, result => Assert.True(result.IsSuccess));
        Assert.Equal([1L, 2L, 3L], await AppliedVersions());
        Assert.Equal(1L, await Scalar("SELECT COUNT(*) FROM notes;"));
    }

    [Theory]
    [InlineData(new[] { 2 })]
    [InlineData(new[] { 1, 3 })]
    [InlineData(new[] { 1, 1 })]
    [InlineData(new[] { 0, 1 })]
    public void Constructor_RejectsMigrationsThatAreNotNumberedOneToN(int[] versions)
    {
        var migrations = versions.Select(v => new Migration(v, $"m{v}", "SELECT 1;")).ToArray();

        Assert.Throws<ArgumentException>(() => Runner(migrations));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Normalise(string sql) => sql.Trim().TrimEnd(';').Trim();

    private static bool IsTransactionControl(string sql) =>
        sql.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase)
        || sql.StartsWith("COMMIT", StringComparison.OrdinalIgnoreCase)
        || sql.StartsWith("END", StringComparison.OrdinalIgnoreCase)
        || sql.StartsWith("ROLLBACK", StringComparison.OrdinalIgnoreCase);

    private static bool IsWrite(string sql) =>
        sql.StartsWith("CREATE", StringComparison.OrdinalIgnoreCase)
        || sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase);

    private static string Iso(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    private MigrationRunner Runner(params Migration[] migrations) =>
        new(new SqliteConnectionFactory(temp.DatabasePath), clock, migrations);

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = await new SqliteConnectionFactory(temp.DatabasePath).OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }

    private async Task<List<long>> AppliedVersions()
    {
        await using var connection = await new SqliteConnectionFactory(temp.DatabasePath).OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM schema_version ORDER BY version;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        var versions = new List<long>();
        while (await reader.ReadAsync(Token))
        {
            versions.Add(reader.GetInt64(0));
        }

        return versions;
    }

    // Runs another runner to completion just before the migrating connection opens, i.e. after the version check.
    private sealed class BeforeOpenConnectionFactory(ISqliteConnectionFactory inner, Func<Task<Result>> before)
        : ISqliteConnectionFactory
    {
        public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
        {
            Assert.True((await before()).IsSuccess);
            return await inner.OpenAsync(cancellationToken);
        }

        public Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) =>
            inner.OpenWithoutJournalChangeAsync(cancellationToken);

        public Task<SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken) =>
            inner.OpenImmutableAsync(cancellationToken);
    }

    // Makes every runner wait until all have opened their connection, and gives migration SQL a way to hold the
    // write lock for a while, so the race between two runners happens on every test run.
    private sealed class RendezvousConnectionFactory(ISqliteConnectionFactory inner, Barrier barrier)
        : ISqliteConnectionFactory
    {
        private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(300);

        public Task<SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) =>
            inner.OpenWithoutJournalChangeAsync(cancellationToken);

        public Task<SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken) =>
            inner.OpenImmutableAsync(cancellationToken);

        public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
        {
            var connection = await inner.OpenAsync(cancellationToken);
            connection.CreateFunction("hold_write_lock", () =>
            {
                Thread.Sleep(HoldTime);
                return 0L;
            });
            barrier.SignalAndWait(cancellationToken);
            return connection;
        }
    }
}
