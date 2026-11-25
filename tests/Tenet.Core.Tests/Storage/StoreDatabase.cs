using Microsoft.Data.Sqlite;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

/// <summary>
/// A temp-file database moved to the newest schema with Tenet's own migrations, for store tests (S-5: real SQLite,
/// never the real home folder, R-TEST-4). Also gives the real redactor, since only it can create a Redacted value.
/// </summary>
internal sealed class StoreDatabase : IDisposable
{
    public static readonly DateTimeOffset MigratedAt = new(2026, 11, 25, 8, 0, 0, TimeSpan.Zero);

    private readonly TempDatabaseFolder temp = new();

    private StoreDatabase() => Connections = new SqliteConnectionFactory(temp.DatabasePath);

    public ISqliteConnectionFactory Connections { get; }

    public string DatabasePath => temp.DatabasePath;

    public IRedactor Redactor { get; } = Tenet.Core.Redaction.Redactor.Create([]).Value;

    public static async Task<StoreDatabase> CreateAsync()
    {
        var database = new StoreDatabase();
        var migrated = await new MigrationRunner(
                database.Connections, new FakeClock(MigratedAt), TenetMigrations.CreateReader().Read())
            .MigrateAsync(Token);
        Assert.True(migrated.IsSuccess);
        return database;
    }

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public Redacted<string> Redact(string text) => Redactor.Redact(text);

    public async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = await Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = await Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Token);
    }

    public Task<SqliteException> ExecuteFailsAsync(string sql) =>
        Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(sql));

    public void Dispose() => temp.Dispose();
}
