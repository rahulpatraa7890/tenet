using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 009 (T5.3; numbered in merge order, DECISIONS P2-1, P5-3): the handoffs table of ARCHITECTURE.md §5, one
// row per session (SPEC.md §7.10).
public sealed class HandoffsMigrationTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Migration009_IsTheHandoffsTable()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.Equal((9, "handoffs"), (migrations[8].Version, migrations[8].Name));
    }

    [Fact]
    public async Task Handoffs_HaveTheColumnsOfTheDataModel()
    {
        using var database = await StoreDatabase.CreateAsync();

        var names = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('handoffs') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        Assert.Equal(
            ["id", "session_id", "task", "done_json", "next_step", "half_done_json", "rejected_json", "updated_at"], names);
    }

    [Fact]
    public async Task ASession_HasOneHandoffRow()
    {
        using var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync("INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');");
        const string Insert =
            "INSERT INTO handoffs (session_id, done_json, half_done_json, rejected_json, updated_at) VALUES ('s1', '[]', '[]', '[]', 't');";
        await database.ExecuteAsync(Insert);

        await database.ExecuteFailsAsync(Insert);
    }

    [Fact]
    public async Task AHandoff_BelongsToAStoredSession()
    {
        using var database = await StoreDatabase.CreateAsync();

        await database.ExecuteFailsAsync(
            "INSERT INTO handoffs (session_id, done_json, half_done_json, rejected_json, updated_at) VALUES ('none', '[]', '[]', '[]', 't');");
    }

    // S-5: the migration-from-previous-version test. A database at version 8 moves to 9 and keeps its data.
    [Fact]
    public async Task DatabaseAtVersionEight_MovesToVersionNine_AndKeepsItsData()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        var connections = new SqliteConnectionFactory(temp.DatabasePath);
        var clock = new FakeClock(StoreDatabase.MigratedAt);
        Assert.True((await new MigrationRunner(connections, clock, migrations.Take(8).ToList()).MigrateAsync(Token)).IsSuccess);
        await using (var connection = await connections.OpenAsync(Token))
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');";
            await insert.ExecuteNonQueryAsync(Token);
        }

        var result = await new MigrationRunner(connections, clock, migrations.Take(9).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        await using var check = await connections.OpenAsync(Token);
        await using var command = check.CreateCommand();
        command.CommandText =
            "SELECT (SELECT MAX(version) FROM schema_version) || ':' || (SELECT COUNT(*) FROM sessions) || ':' || (SELECT COUNT(*) FROM handoffs);";
        Assert.Equal("9:1:0", await command.ExecuteScalarAsync(Token));
    }

    private static CancellationToken Token => StoreDatabase.Token;
}
