using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 001 (T1.5): the capture tables of ARCHITECTURE.md §5, sessions, events, ai_edits and commits.
public sealed class CaptureMigrationTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void TenetMigrations_StartWithMigrationOne()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.NotEmpty(migrations);
        Assert.Equal(1, migrations[0].Version);
        Assert.Equal("capture", migrations[0].Name);
    }

    // S-5: the migration-from-previous-version test. Before 001 the database has only an empty schema_version; it moves
    // through every migration to the newest version (007 since T2.8, which added the leases table).
    [Fact]
    public async Task DatabaseAtVersionZero_MovesToTheNewestVersionWithTheCaptureTables()
    {
        await Execute("CREATE TABLE schema_version (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL);");

        var result = await Runner().MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal((long)TenetMigrations.CreateReader().Read().Count, await Scalar("SELECT MAX(version) FROM schema_version;"));
        Assert.Equal(
            ["ai_edits", "clusters", "commits", "corrections", "events", "handoffs", "leases", "llm_results", "llm_usage", "rule_candidates", "rule_local_demotions", "rules", "schema_version", "sessions", "violations"],
            await Strings("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;"));
    }

    [Theory]
    [InlineData("sessions", "id,tool,model,transcript_path,read_offset,started_at,ended_at,status,transcript_missing_noted")]
    [InlineData("events", "id,session_id,line_offset,seq,ts,kind,file,payload_json,chat_scanned_at")]
    [InlineData("ai_edits", "id,session_id,line_offset,seq,model,file,before_hash,after_text,ts,source,matched_commit_sha")]
    [InlineData("commits", "sha,patch_id,ts,author,message,files_json,corrections_scanned_at")]
    public async Task Tables_HaveTheColumnsOfTheDataModel(string table, string columns)
    {
        await Runner().MigrateAsync(Token);

        Assert.Equal(columns.Split(','), await Strings($"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;"));
    }

    // ARCHITECTURE.md §5 and DECISIONS.md P24: an AI edit is live unless history import says otherwise.
    [Fact]
    public async Task FR23_AiEditSource_IsLiveByDefault()
    {
        await Runner().MigrateAsync(Token);
        await InsertSession();

        await Execute("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ('s1', 0, 0, 'm', 'a.ts', 'x', 't');");

        Assert.Equal("live", await Scalar("SELECT source FROM ai_edits;"));
    }

    [Fact]
    public async Task NewSession_IsActiveAndUnreadByDefault()
    {
        await Runner().MigrateAsync(Token);

        await Execute("INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');");

        Assert.Equal("active", await Scalar("SELECT status FROM sessions;"));
        Assert.Equal(0L, await Scalar("SELECT read_offset FROM sessions;"));
    }

    // ARCHITECTURE.md §5: merge and empty commits have no patch id.
    [Fact]
    public async Task CommitPatchId_MayBeNull()
    {
        await Runner().MigrateAsync(Token);

        await Execute("INSERT INTO commits (sha, ts, author, message, files_json) VALUES ('ab', 't', 'a', 'm', '[]');");

        Assert.Equal(DBNull.Value, await Scalar("SELECT patch_id FROM commits;"));
    }

    // S-5 and SPEC.md §7.1 step 3 (owner decision 2026-11-26): migration 002 adds the "missing transcript noted" flag
    // to sessions stored at version 1; each starts not noted, and nothing else changes.
    [Fact]
    public async Task DatabaseAtVersionOne_MovesToVersionTwo_AndKeepsItsSessions()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        Assert.Equal((2, "missing_transcript_noted"), (migrations[1].Version, migrations[1].Name));
        Assert.True((await Runner(migrations.Take(1).ToList()).MigrateAsync(Token)).IsSuccess);
        await Execute("INSERT INTO sessions (id, tool, model, started_at, read_offset) VALUES ('s1', 'claude-code', 'm', 't', 42);");

        var result = await Runner(migrations.Take(2).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(2L, await Scalar("SELECT MAX(version) FROM schema_version;"));
        Assert.Equal(42L, await Scalar("SELECT read_offset FROM sessions WHERE id = 's1';"));
        Assert.Equal(0L, await Scalar("SELECT transcript_missing_noted FROM sessions WHERE id = 's1';"));
    }

    // The closed value sets of ARCHITECTURE.md §5 are enforced by the schema too, not only by the stores.
    [Theory]
    [InlineData("INSERT INTO sessions (id, tool, model, started_at) VALUES ('s2', 'codex', 'm', 't');")]
    [InlineData("INSERT INTO sessions (id, tool, model, started_at, status) VALUES ('s2', 'cursor', 'm', 't', 'paused');")]
    [InlineData("INSERT INTO sessions (id, tool, model, started_at, read_offset) VALUES ('s2', 'cursor', 'm', 't', -1);")]
    [InlineData("INSERT INTO sessions (id, tool, model, started_at, transcript_missing_noted) VALUES ('s2', 'cursor', 'm', 't', 2);")]
    [InlineData("INSERT INTO events (session_id, line_offset, seq, ts, kind, payload_json) VALUES ('s1', 0, 0, 't', 'note', '{}');")]
    [InlineData("INSERT INTO events (session_id, line_offset, seq, ts, kind, payload_json) VALUES ('s1', -1, 0, 't', 'edit', '{}');")]
    [InlineData("INSERT INTO events (session_id, line_offset, seq, ts, kind, payload_json) VALUES ('s1', 0, -1, 't', 'edit', '{}');")]
    [InlineData("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts, source) VALUES ('s1', 0, 0, 'm', 'a.ts', 'x', 't', 'import');")]
    [InlineData("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ('s1', -1, 0, 'm', 'a.ts', 'x', 't');")]
    [InlineData("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ('s1', 0, -1, 'm', 'a.ts', 'x', 't');")]
    public async Task ValuesOutsideTheDataModel_AreRejected(string insert)
    {
        await Runner().MigrateAsync(Token);
        await InsertSession();

        var error = await Assert.ThrowsAsync<SqliteException>(() => Execute(insert));

        Assert.Contains("CHECK", error.Message, StringComparison.Ordinal);
    }

    // SPEC.md §7.1 step 4: a re-read transcript line must never be stored twice.
    [Theory]
    [InlineData("INSERT INTO events (session_id, line_offset, seq, ts, kind, payload_json) VALUES ('s1', 7, 1, 't', 'edit', '{}');")]
    [InlineData("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ('s1', 7, 1, 'm', 'a.ts', 'x', 't');")]
    public async Task EventsAndAiEdits_AreUniquePerSessionLineOffsetAndSeq(string insert)
    {
        await Runner().MigrateAsync(Token);
        await InsertSession();
        await Execute(insert);

        var error = await Assert.ThrowsAsync<SqliteException>(() => Execute(insert));

        Assert.Contains("UNIQUE", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("INSERT INTO events (session_id, line_offset, seq, ts, kind, payload_json) VALUES ('nobody', 0, 0, 't', 'edit', '{}');")]
    [InlineData("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ('nobody', 0, 0, 'm', 'a.ts', 'x', 't');")]
    public async Task EventsAndAiEdits_BelongToAStoredSession(string insert)
    {
        await Runner().MigrateAsync(Token);

        var error = await Assert.ThrowsAsync<SqliteException>(() => Execute(insert));

        Assert.Contains("FOREIGN KEY", error.Message, StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private MigrationRunner Runner() => Runner(TenetMigrations.CreateReader().Read());

    private MigrationRunner Runner(IReadOnlyList<Migration> migrations) =>
        new(new SqliteConnectionFactory(temp.DatabasePath), new FakeClock(StoreDatabase.MigratedAt), migrations);

    private Task InsertSession() =>
        Execute("INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');");

    private async Task Execute(string sql)
    {
        await using var connection = await new SqliteConnectionFactory(temp.DatabasePath).OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Token);
    }

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = await new SqliteConnectionFactory(temp.DatabasePath).OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }

    private async Task<List<string>> Strings(string sql)
    {
        await using var connection = await new SqliteConnectionFactory(temp.DatabasePath).OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var values = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
