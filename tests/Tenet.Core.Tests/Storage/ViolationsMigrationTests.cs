using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// T4.1's migration (numbered in merge order, DECISIONS P2-1; W4-d T4.1): the violations and rule_local_demotions
// tables of ARCHITECTURE.md §5. The tests find the migration by name, so a renumbering at merge time changes no test.
public sealed class ViolationsMigrationTests : IDisposable
{
    private const string Violation =
        """
        INSERT INTO violations (rule_id, mode, model, tool, source, session_id, file, line, content_hash, occurrence, ts, status, reason)
        VALUES ('no-db', 'warn', 'm', NULL, 'pre-commit', NULL, 'src/a.ts', 3, 'h', 0, 't', 'open', NULL);
        """;

    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void TheViolationsMigration_IsEmbedded()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        Assert.Single(migrations, migration => migration.Name == "violations");
    }

    // The health query (SPEC.md §7.12) reads only a covering index, in rule order, with no temporary sort for GROUP BY:
    // the plan EXPLAIN QUERY PLAN chose over an index on (ts) alone, which the planner left unused.
    [Fact]
    public async Task TheHealthQuery_ReadsOnlyACoveringIndex()
    {
        using var database = await StoreDatabase.CreateAsync();

        var plan = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + SqliteRuleHealthStore.HealthQuery;
        command.Parameters.AddWithValue("$since", "2026-11-14T12:00:00.0000000+00:00");
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            plan.Add(reader.GetString(3));
        }

        Assert.Equal(["SCAN violations USING COVERING INDEX violations_health"], plan);
    }

    [Fact]
    public async Task Violations_HaveTheColumnsOfTheDataModel()
    {
        using var database = await StoreDatabase.CreateAsync();

        Assert.Equal(
            ["id", "rule_id", "mode", "model", "tool", "source", "session_id", "file", "line", "content_hash", "occurrence", "ts", "status", "reason"],
            await ColumnsAsync(database, "violations"));
    }

    [Fact]
    public async Task RuleLocalDemotions_HaveTheColumnsOfTheDataModel()
    {
        using var database = await StoreDatabase.CreateAsync();

        Assert.Equal(
            ["rule_id", "demoted_to", "false_alarm_rate", "sample", "at"], await ColumnsAsync(database, "rule_local_demotions"));
    }

    [Theory]
    [InlineData("'warn', 'm', NULL, 'pre-commit'", "'open'")]
    [InlineData("'shadow', 'm', 'claude-code', 'hook'", "'fixed'")]
    [InlineData("'block', 'm', 'cursor', 'ci'", "'wrong'")]
    [InlineData("'warn', 'm', NULL, 'check'", "'not_wanted'")]
    [InlineData("'warn', 'm', NULL, 'check'", "'suppressed'")]
    [InlineData("'warn', 'm', NULL, 'check'", "'bypassed'")]
    public async Task Violations_AcceptTheKnownValues(string modeModelToolSource, string status)
    {
        using var database = await StoreDatabase.CreateAsync();

        await database.ExecuteAsync(
            $"INSERT INTO violations (rule_id, mode, model, tool, source, session_id, file, line, content_hash, occurrence, ts, status) VALUES ('r', {modeModelToolSource}, NULL, 'f', 1, 'h', 0, 't', {status});");

        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Theory]
    [InlineData("mode", "'off'")]
    [InlineData("tool", "'codex'")]
    [InlineData("source", "'review'")]
    [InlineData("status", "'closed'")]
    [InlineData("line", "0")]
    [InlineData("occurrence", "-1")]
    public async Task Violations_RefuseAnUnknownValue(string column, string value)
    {
        using var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync(Violation);

        await database.ExecuteFailsAsync($"UPDATE violations SET {column} = {value};");
    }

    // DECISIONS T4.3-1 (replacing W4-d T4.1 (2)): unique on (rule_id, file, coalesce(session_id, ''), source,
    // content_hash, occurrence), so a sessionless run deduplicates too.
    [Fact]
    public async Task FR10_TheSameSessionlessViolation_IsStoredOnce()
    {
        using var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync(Violation);

        await database.ExecuteFailsAsync(Violation);
    }

    // DECISIONS T4.3-1: the line is not part of the key, so a moved line cannot add a second row.
    [Fact]
    public async Task FR10_AViolationDifferingOnlyInItsLine_IsTheSameViolation()
    {
        using var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync(Violation);

        await database.ExecuteFailsAsync(Violation.Replace("'src/a.ts', 3,", "'src/a.ts', 4,", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("rule_id", "'other'")]
    [InlineData("file", "'src/b.ts'")]
    [InlineData("occurrence", "1")]
    [InlineData("session_id", "'s1'")]
    [InlineData("source", "'ci'")]
    [InlineData("content_hash", "'h2'")]
    public async Task FR10_AViolationDifferingInOneKeyColumn_IsStoredBeside(string column, string value)
    {
        using var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync(Violation);
        string[] columns = ["rule_id", "mode", "model", "tool", "source", "session_id", "file", "line", "content_hash", "occurrence", "ts", "status"];
        var copied = columns.Select(name => name == column ? value : name);

        await database.ExecuteAsync(
            $"INSERT INTO violations ({string.Join(", ", columns)}) SELECT {string.Join(", ", copied)} FROM violations WHERE id = 1;");

        Assert.Equal(2L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Fact]
    public async Task RuleLocalDemotions_HoldOneRowPerRule_DemotedToWarnOrShadow()
    {
        using var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync(
            "INSERT INTO rule_local_demotions (rule_id, demoted_to, false_alarm_rate, sample, at) VALUES ('r', 'warn', 0.5, 10, 't');");

        await database.ExecuteFailsAsync(
            "INSERT INTO rule_local_demotions (rule_id, demoted_to, false_alarm_rate, sample, at) VALUES ('r', 'shadow', 0.5, 10, 't');");
        await database.ExecuteFailsAsync(
            "INSERT INTO rule_local_demotions (rule_id, demoted_to, false_alarm_rate, sample, at) VALUES ('s', 'block', 0.5, 10, 't');");
        await database.ExecuteFailsAsync(
            "INSERT INTO rule_local_demotions (rule_id, demoted_to, false_alarm_rate, sample, at) VALUES ('s', 'off', 0.5, 10, 't');");
    }

    // S-5: the migration-from-previous-version test. A database at the version before moves to this one and keeps its data.
    [Fact]
    public async Task DatabaseAtThePreviousVersion_MovesToThisOne_AndKeepsItsData()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        var version = migrations.Single(migration => migration.Name == "violations").Version;
        var connections = new SqliteConnectionFactory(temp.DatabasePath);
        var clock = new FakeClock(StoreDatabase.MigratedAt);
        Assert.True((await new MigrationRunner(connections, clock, migrations.Take(version - 1).ToList()).MigrateAsync(Token)).IsSuccess);
        await using (var connection = await connections.OpenAsync(Token))
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');";
            await insert.ExecuteNonQueryAsync(Token);
        }

        var result = await new MigrationRunner(connections, clock, migrations.Take(version).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        await using var check = await connections.OpenAsync(Token);
        await using var command = check.CreateCommand();
        command.CommandText =
            "SELECT (SELECT MAX(version) FROM schema_version) || ':' || (SELECT COUNT(*) FROM sessions) || ':' || (SELECT COUNT(*) FROM violations) || ':' || (SELECT COUNT(*) FROM rule_local_demotions);";
        Assert.Equal($"{version}:1:0:0", await command.ExecuteScalarAsync(Token));
    }

    private static async Task<List<string>> ColumnsAsync(StoreDatabase database, string table)
    {
        var names = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static CancellationToken Token => StoreDatabase.Token;
}
