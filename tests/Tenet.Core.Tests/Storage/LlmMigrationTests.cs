using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 004 (T2.5; DECISIONS P2-1): llm_results and llm_usage of ARCHITECTURE.md §5 and SPEC.md §9.1.
public sealed class LlmMigrationTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Migration004_IsTheLlmTables()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.Equal((4, "llm"), (migrations[3].Version, migrations[3].Name));
    }

    [Theory]
    [InlineData("llm_results", "call_id,prompt_version,model,input_hash,output_json,created_at")]
    [InlineData("llm_usage", "id,call_id,model,input_tokens,cache_read_tokens,cache_write_tokens,output_tokens,latency_ms,outcome,from_cache,at")]
    public async Task Tables_HaveTheColumnsOfTheDataModel(string table, string columns)
    {
        using var database = await StoreDatabase.CreateAsync();

        var names = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        Assert.Equal(columns.Split(','), names);
    }

    // S-5: the migration-from-previous-version test. A database at version 3 moves to 4 and keeps its sessions.
    [Fact]
    public async Task DatabaseAtVersionThree_MovesToVersionFour_AndKeepsItsRows()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        var connections = new SqliteConnectionFactory(temp.DatabasePath);
        var clock = new FakeClock(StoreDatabase.MigratedAt);
        Assert.True((await new MigrationRunner(connections, clock, migrations.Take(3).ToList()).MigrateAsync(Token)).IsSuccess);
        await using (var connection = await connections.OpenAsync(Token))
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');";
            await insert.ExecuteNonQueryAsync(Token);
        }

        var result = await new MigrationRunner(connections, clock, migrations.Take(4).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        await using var check = await connections.OpenAsync(Token);
        await using var command = check.CreateCommand();
        command.CommandText = "SELECT (SELECT MAX(version) FROM schema_version) || ':' || (SELECT COUNT(*) FROM sessions) || ':' || (SELECT COUNT(*) FROM llm_results);";
        Assert.Equal("4:1:0", await command.ExecuteScalarAsync(Token));
    }

    // The closed value sets are enforced by the schema too, not only by the store.
    [Theory]
    [InlineData("INSERT INTO llm_usage (call_id, model, outcome, at) VALUES ('C1', 'm', 'cached', 't');")]
    [InlineData("INSERT INTO llm_usage (call_id, model, outcome, from_cache, at) VALUES ('C1', 'm', 'valid', 2, 't');")]
    [InlineData("INSERT INTO llm_usage (call_id, model, outcome, input_tokens, at) VALUES ('C1', 'm', 'valid', -1, 't');")]
    [InlineData("INSERT INTO llm_results (call_id, prompt_version, model, input_hash, output_json, created_at) VALUES ('C1', 'v', 'm', 'h', '{}', 't'), ('C1', 'v', 'm', 'h', '{}', 't');")]
    public async Task Schema_RejectsValuesOutsideTheDataModel(string sql)
    {
        using var database = await StoreDatabase.CreateAsync();

        await database.ExecuteFailsAsync(sql);
    }

    private static CancellationToken Token => StoreDatabase.Token;
}
