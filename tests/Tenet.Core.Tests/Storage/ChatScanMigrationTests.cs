using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 005 (T2.6; numbered in merge order, DECISIONS P2-1, P2-30): events.chat_scanned_at, the bookkeeping of chat
// corrections (SPEC.md §7.3; ARCHITECTURE.md §5).
public sealed class ChatScanMigrationTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Migration005_IsTheChatScanColumn()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.Equal((5, "chat_scan"), (migrations[4].Version, migrations[4].Name));
    }

    [Fact]
    public async Task Events_HaveTheColumnsOfTheDataModel()
    {
        using var database = await StoreDatabase.CreateAsync();

        var names = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('events') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        Assert.Equal(["id", "session_id", "line_offset", "seq", "ts", "kind", "file", "payload_json", "chat_scanned_at"], names);
    }

    // S-5: the migration-from-previous-version test. A database at version 4 moves to 5, keeps its events, and every
    // existing user message is not yet judged.
    [Fact]
    public async Task DatabaseAtVersionFour_MovesToVersionFive_AndKeepsItsEvents_NotYetJudged()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        var connections = new SqliteConnectionFactory(temp.DatabasePath);
        var clock = new FakeClock(StoreDatabase.MigratedAt);
        Assert.True((await new MigrationRunner(connections, clock, migrations.Take(4).ToList()).MigrateAsync(Token)).IsSuccess);
        await using (var connection = await connections.OpenAsync(Token))
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');" +
                "INSERT INTO events (session_id, line_offset, seq, ts, kind, payload_json) VALUES ('s1', 0, 0, 't', 'user_msg', '{\"text\":\"no\"}');";
            await insert.ExecuteNonQueryAsync(Token);
        }

        var result = await new MigrationRunner(connections, clock, migrations.Take(5).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        await using var check = await connections.OpenAsync(Token);
        await using var command = check.CreateCommand();
        command.CommandText =
            "SELECT (SELECT MAX(version) FROM schema_version) || ':' || COUNT(*) || ':' || SUM(chat_scanned_at IS NULL) FROM events;";
        Assert.Equal("5:1:1", await command.ExecuteScalarAsync(Token));
    }

    private static CancellationToken Token => StoreDatabase.Token;
}
