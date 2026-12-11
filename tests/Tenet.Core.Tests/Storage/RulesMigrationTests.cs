using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 006 (T3.1; numbered in merge order after T2.6's 005, DECISIONS P3-1 k): the `rules` index of ARCHITECTURE.md §5.
public sealed class RulesMigrationTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Migration005_IsTheRulesIndex()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.Equal((6, "rules"), (migrations[5].Version, migrations[5].Name));
    }

    [Fact]
    public async Task Table_HasTheColumnsOfTheDataModel()
    {
        using var database = await StoreDatabase.CreateAsync();

        var names = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('rules') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        Assert.Equal(["id", "summary", "check_path", "created_from", "approved_by", "approved_at", "mode"], names);
    }

    // S-5: the migration-from-previous-version test. A database at version 5 moves to 6 and keeps its rows.
    [Fact]
    public async Task DatabaseAtVersionFive_MovesToVersionSix_AndKeepsItsRows()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        var connections = new SqliteConnectionFactory(temp.DatabasePath);
        var clock = new FakeClock(StoreDatabase.MigratedAt);
        Assert.True((await new MigrationRunner(connections, clock, migrations.Take(5).ToList()).MigrateAsync(Token)).IsSuccess);
        await using (var connection = await connections.OpenAsync(Token))
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');";
            await insert.ExecuteNonQueryAsync(Token);
        }

        var result = await new MigrationRunner(connections, clock, migrations.Take(6).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        await using var check = await connections.OpenAsync(Token);
        await using var command = check.CreateCommand();
        command.CommandText = "SELECT (SELECT MAX(version) FROM schema_version) || ':' || (SELECT COUNT(*) FROM sessions) || ':' || (SELECT COUNT(*) FROM rules);";
        Assert.Equal("6:1:0", await command.ExecuteScalarAsync(Token));
    }

    // The closed value set of `mode` and the key are enforced by the schema too, not only by the store.
    [Theory]
    [InlineData("INSERT INTO rules (id, summary, check_path, created_from, approved_by, approved_at, mode) VALUES ('a', 's', 'p', 'chat', 'b', '2026-12-11', 'enforce');")]
    [InlineData("INSERT INTO rules (id, summary, check_path, created_from, approved_by, approved_at, mode) VALUES ('a', 's', 'p', 'chat', 'b', '2026-12-11', 'warn'), ('a', 's', 'p', 'chat', 'b', '2026-12-11', 'warn');")]
    public async Task Schema_RejectsValuesOutsideTheDataModel(string sql)
    {
        using var database = await StoreDatabase.CreateAsync();

        await database.ExecuteFailsAsync(sql);
    }

    private static CancellationToken Token => StoreDatabase.Token;
}
