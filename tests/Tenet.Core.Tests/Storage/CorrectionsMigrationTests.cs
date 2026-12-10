using Microsoft.Data.Sqlite;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 003 (T2.1, DECISIONS P2-1, P2-3, P2-15, P2-20): the corrections and clusters tables of ARCHITECTURE.md §5,
// and the bookkeeping columns of silent-correction detection on commits and ai_edits (SPEC.md §7.2).
public sealed class CorrectionsMigrationTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void MigrationThree_IsCorrections()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.Equal((3, "corrections"), (migrations[2].Version, migrations[2].Name));
    }

    // S-5: the migration-from-previous-version test. A database at version 2 keeps its sessions, AI edits and commits;
    // every existing AI edit is not yet matched and every existing commit not yet scanned (SPEC.md §7.2).
    [Fact]
    public async Task DatabaseAtVersionTwo_MovesToVersionThree_AndKeepsItsCaptureRows()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        Assert.True((await Runner(migrations.Take(2).ToList()).MigrateAsync(Token)).IsSuccess);
        await InsertSession();
        await Execute("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ('s1', 0, 0, 'm', 'a.ts', 'x', 't');");
        await Execute("INSERT INTO commits (sha, ts, author, message, files_json) VALUES ('c1', 't', 'a', 'm', '[]');");

        var result = await Runner(migrations.Take(3).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(3L, await Scalar("SELECT MAX(version) FROM schema_version;"));
        Assert.Equal("x", await Scalar("SELECT after_text FROM ai_edits;"));
        Assert.Equal(DBNull.Value, await Scalar("SELECT matched_commit_sha FROM ai_edits;"));
        Assert.Equal(DBNull.Value, await Scalar("SELECT corrections_scanned_at FROM commits WHERE sha = 'c1';"));
        Assert.Equal(0L, await Scalar("SELECT COUNT(*) FROM corrections;"));
        Assert.Equal(0L, await Scalar("SELECT COUNT(*) FROM clusters;"));
    }

    [Theory]
    [InlineData("clusters", "id,rule_statement,language,status,close_reason,independent_size,created_at")]
    [InlineData("corrections", "id,source,session_id,model,commit_sha,file,language,ts,before,after,rule_statement,cluster_id,evidence_ref")]
    public async Task Tables_HaveTheColumnsOfTheDataModel(string table, string columns)
    {
        await Runner().MigrateAsync(Token);

        Assert.Equal(columns.Split(','), await Strings($"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;"));
    }

    [Fact]
    public async Task NewCluster_IsOpenWithSizeZeroByDefault()
    {
        await Runner().MigrateAsync(Token);

        await Execute("INSERT INTO clusters (rule_statement, language, created_at) VALUES ('r', 'typescript', 't');");

        Assert.Equal("open", await Scalar("SELECT status FROM clusters;"));
        Assert.Equal(0L, await Scalar("SELECT independent_size FROM clusters;"));
    }

    // DECISIONS P2-15: the CHECK allows only the v1 sources; review and bugfix are v2. The other closed value sets of
    // ARCHITECTURE.md §5 are enforced by the schema too, not only by the stores.
    [Theory]
    [InlineData("INSERT INTO corrections (source, session_id, model, file, language, ts, before, evidence_ref) VALUES ('review', 's1', 'm', 'a.ts', 'ts', 't', 'b', 'e');")]
    [InlineData("INSERT INTO corrections (source, session_id, model, file, language, ts, before, evidence_ref) VALUES ('bugfix', 's1', 'm', 'a.ts', 'ts', 't', 'b', 'e');")]
    [InlineData("INSERT INTO corrections (source, session_id, model, commit_sha, file, language, ts, before, evidence_ref) VALUES ('chat', 's1', 'm', 'c1', 'a.ts', 'ts', 't', 'b', 'e');")]
    [InlineData("INSERT INTO corrections (source, session_id, model, file, language, ts, before, after, evidence_ref) VALUES ('silent_git', 's1', 'm', 'a.ts', 'ts', 't', 'b', 'a', 'e');")]
    [InlineData("INSERT INTO corrections (source, session_id, model, commit_sha, file, language, ts, before, evidence_ref) VALUES ('silent_git', 's1', 'm', 'c1', 'a.ts', 'ts', 't', 'b', 'e');")]
    [InlineData("INSERT INTO clusters (rule_statement, language, created_at, status) VALUES ('r', 'ts', 't', 'merged');")]
    [InlineData("INSERT INTO clusters (rule_statement, language, created_at, independent_size) VALUES ('r', 'ts', 't', -1);")]
    public async Task ValuesOutsideTheDataModel_AreRejected(string insert)
    {
        await Runner().MigrateAsync(Token);
        await InsertSession();
        await Execute("INSERT INTO commits (sha, ts, author, message, files_json) VALUES ('c1', 't', 'a', 'm', '[]');");

        var error = await Assert.ThrowsAsync<SqliteException>(() => Execute(insert));

        Assert.Contains("CHECK", error.Message, StringComparison.Ordinal);
    }

    // DECISIONS P2-15: (source, evidence_ref) is unique, so a resumed learn never stores a correction twice.
    [Fact]
    public async Task Corrections_AreUniquePerSourceAndEvidenceRef()
    {
        await Runner().MigrateAsync(Token);
        await InsertSession();
        const string insert =
            "INSERT INTO corrections (source, session_id, model, file, language, ts, before, evidence_ref) VALUES ('chat', 's1', 'm', 'a.ts', 'ts', 't', 'b', 'e');";
        await Execute(insert);

        var error = await Assert.ThrowsAsync<SqliteException>(() => Execute(insert));

        Assert.Contains("UNIQUE", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("INSERT INTO corrections (source, session_id, model, file, language, ts, before, evidence_ref) VALUES ('chat', 'nobody', 'm', 'a.ts', 'ts', 't', 'b', 'e');")]
    [InlineData("INSERT INTO corrections (source, session_id, model, commit_sha, file, language, ts, before, after, evidence_ref) VALUES ('silent_git', 's1', 'm', 'nothing', 'a.ts', 'ts', 't', 'b', 'a', 'e');")]
    [InlineData("INSERT INTO corrections (source, session_id, model, file, language, ts, before, cluster_id, evidence_ref) VALUES ('chat', 's1', 'm', 'a.ts', 'ts', 't', 'b', 99, 'e');")]
    [InlineData("UPDATE ai_edits SET matched_commit_sha = 'nothing';")]
    public async Task References_PointAtStoredRows(string statement)
    {
        await Runner().MigrateAsync(Token);
        await InsertSession();
        await Execute("INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ('s1', 0, 0, 'm', 'a.ts', 'x', 't');");

        var error = await Assert.ThrowsAsync<SqliteException>(() => Execute(statement));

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
