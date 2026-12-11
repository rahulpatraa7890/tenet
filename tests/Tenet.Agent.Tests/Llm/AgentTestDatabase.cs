using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Tests.Llm;

/// <summary>A temp-file database at the newest schema, with the real redactor and a fixed clock (R-TEST-4).</summary>
internal sealed class AgentTestDatabase : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "tenet-tests", Guid.NewGuid().ToString("N"));

    private AgentTestDatabase()
    {
        Directory.CreateDirectory(folder);
        Connections = new SqliteConnectionFactory(Path.Combine(folder, "tenet.db"));
        Results = new SqliteLlmResultStore(Connections);
        Usage = new SqliteLlmUsageStore(Connections);
    }

    public ISqliteConnectionFactory Connections { get; }

    public SqliteLlmResultStore Results { get; }

    public SqliteLlmUsageStore Usage { get; }

    public IRedactor Redactor { get; } = Tenet.Core.Redaction.Redactor.Create([]).Value;

    public IClock Clock { get; } = new FixedClock(Now);

    public static async Task<AgentTestDatabase> CreateAsync()
    {
        var database = new AgentTestDatabase();
        var migrated = await new MigrationRunner(database.Connections, database.Clock, TenetMigrations.CreateReader().Read())
            .MigrateAsync(TestContext.Current.CancellationToken);
        Assert.True(migrated.IsSuccess);
        return database;
    }

    public async Task<IReadOnlyList<string>> RowsAsync(string sql)
    {
        var rows = new List<string>();
        await using var connection = await Connections.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = await Connections.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        Directory.Delete(folder, recursive: true);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
