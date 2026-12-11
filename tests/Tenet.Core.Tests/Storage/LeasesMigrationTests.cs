using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 007 (T2.8; numbered in merge order after T3.1's 006, DECISIONS P2-1, P2-22): the leases table that
// keeps one `tenet learn` running at a time (SPEC.md §9; ARCHITECTURE.md §5).
public sealed class LeasesMigrationTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Migration007_IsTheLeasesTable()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.Equal((7, "leases"), (migrations[6].Version, migrations[6].Name));
    }

    [Fact]
    public async Task Leases_HaveTheColumnsOfTheDataModel()
    {
        using var database = await StoreDatabase.CreateAsync();

        var names = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('leases') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        Assert.Equal(["name", "holder", "expires_at"], names);
    }

    [Fact]
    public async Task ALeaseName_IsHeldOnce()
    {
        using var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync("INSERT INTO leases (name, holder, expires_at) VALUES ('learn', 'a', 't');");

        await database.ExecuteFailsAsync("INSERT INTO leases (name, holder, expires_at) VALUES ('learn', 'b', 't');");
    }

    // S-5: the migration-from-previous-version test. A database at version 6 moves to 7 and keeps its data.
    [Fact]
    public async Task DatabaseAtVersionSix_MovesToVersionSeven_AndKeepsItsData()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        var connections = new SqliteConnectionFactory(temp.DatabasePath);
        var clock = new FakeClock(StoreDatabase.MigratedAt);
        Assert.True((await new MigrationRunner(connections, clock, migrations.Take(6).ToList()).MigrateAsync(Token)).IsSuccess);
        await using (var connection = await connections.OpenAsync(Token))
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');";
            await insert.ExecuteNonQueryAsync(Token);
        }

        var result = await new MigrationRunner(connections, clock, migrations.Take(7).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        await using var check = await connections.OpenAsync(Token);
        await using var command = check.CreateCommand();
        command.CommandText =
            "SELECT (SELECT MAX(version) FROM schema_version) || ':' || (SELECT COUNT(*) FROM sessions) || ':' || (SELECT COUNT(*) FROM leases);";
        Assert.Equal("7:1:0", await command.ExecuteScalarAsync(Token));
    }

    private static CancellationToken Token => StoreDatabase.Token;
}
