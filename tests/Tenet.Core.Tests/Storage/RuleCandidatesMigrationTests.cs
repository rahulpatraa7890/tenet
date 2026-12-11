using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 008 (T3.4; numbered in merge order after T2.8's 007, DECISIONS P3-4 j): the rule_candidates table of
// ARCHITECTURE.md §5. Found by name, not by a fixed position, so renumbering at merge does not break these tests.
public sealed class RuleCandidatesMigrationTests : IDisposable
{
    private const string Columns =
        "origin, cluster_id, rule_id, summary, rationale, language, files_json, check_kind, check_body, fix, "
        + "fix_rejected_reason, message, examples_json, source_pack, source_rule, backtest_json, status";

    private readonly TempDatabaseFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void TheRuleCandidatesMigration_ComesAfterTheLeases()
    {
        var migrations = TenetMigrations.CreateReader().Read();

        var candidates = Assert.Single(migrations, migration => migration.Name == "rule_candidates");
        Assert.True(candidates.Version > migrations.Single(migration => migration.Name == "leases").Version);
    }

    [Fact]
    public async Task Table_HasTheColumnsOfTheDataModel()
    {
        using var database = await StoreDatabase.CreateAsync();

        var names = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('rule_candidates') ORDER BY cid;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        Assert.Equal(["id", .. Columns.Split(", ")], names);
    }

    // S-5: the migration-from-previous-version test. A database at the version before this migration moves to it and
    // keeps its rows.
    [Fact]
    public async Task DatabaseAtThePreviousVersion_MovesToThisMigration_AndKeepsItsRows()
    {
        var migrations = TenetMigrations.CreateReader().Read();
        var index = migrations.ToList().FindIndex(migration => migration.Name == "rule_candidates");
        var connections = new SqliteConnectionFactory(temp.DatabasePath);
        var clock = new FakeClock(StoreDatabase.MigratedAt);
        Assert.True((await new MigrationRunner(connections, clock, migrations.Take(index).ToList()).MigrateAsync(Token)).IsSuccess);
        await using (var connection = await connections.OpenAsync(Token))
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO sessions (id, tool, model, started_at) VALUES ('s1', 'claude-code', 'm', 't');";
            await insert.ExecuteNonQueryAsync(Token);
        }

        var result = await new MigrationRunner(connections, clock, migrations.Take(index + 1).ToList()).MigrateAsync(Token);

        Assert.True(result.IsSuccess);
        await using var check = await connections.OpenAsync(Token);
        await using var command = check.CreateCommand();
        command.CommandText =
            "SELECT (SELECT MAX(version) FROM schema_version) || ':' || (SELECT COUNT(*) FROM sessions) || ':' || (SELECT COUNT(*) FROM rule_candidates);";
        Assert.Equal($"{migrations[index].Version}:1:0", await command.ExecuteScalarAsync(Token));
    }

    [Fact]
    public async Task Schema_AcceptsOneCandidateOfEachOrigin()
    {
        using var database = await DatabaseWithClusterAsync();

        await database.ExecuteAsync(Insert(Learned()) + Insert(Words().With("rule_id", "'b'")) + Insert(Imported().With("rule_id", "'c'")));

        Assert.Equal(3L, await database.ScalarAsync("SELECT COUNT(*) FROM rule_candidates;"));
    }

    // The closed value sets, the origin rules and the uniqueness of DECISIONS P3-4 are enforced by the schema too.
    [Theory]
    [InlineData("origin", "'review'")]
    [InlineData("status", "'enforced'")]
    [InlineData("check_kind", "'semgrep'")]
    [InlineData("cluster_id", "NULL")]
    [InlineData("examples_json", "'[]'")]
    [InlineData("source_pack", "'p'")]
    [InlineData("source_rule", "'r'")]
    public async Task Schema_RefusesALearnedCandidateOutsideTheDataModel(string column, string value)
    {
        using var database = await DatabaseWithClusterAsync();

        await database.ExecuteFailsAsync(Insert(Learned().With(column, value)));
    }

    [Theory]
    [InlineData("cluster_id", "1")]
    [InlineData("examples_json", "NULL")]
    [InlineData("source_pack", "'p'")]
    public async Task Schema_RefusesAWordsCandidateOutsideTheDataModel(string column, string value)
    {
        using var database = await DatabaseWithClusterAsync();

        await database.ExecuteFailsAsync(Insert(Words().With(column, value)));
    }

    [Theory]
    [InlineData("cluster_id", "1")]
    [InlineData("examples_json", "NULL")]
    [InlineData("source_pack", "NULL")]
    [InlineData("source_rule", "NULL")]
    public async Task Schema_RefusesAnImportedCandidateOutsideTheDataModel(string column, string value)
    {
        using var database = await DatabaseWithClusterAsync();

        await database.ExecuteFailsAsync(Insert(Imported().With(column, value)));
    }

    // SPEC.md §7.19 step 2: a rejected fix is dropped and only its reason kept.
    [Fact]
    public async Task Schema_RefusesAFixTogetherWithAFixRejectedReason()
    {
        using var database = await DatabaseWithClusterAsync();

        await database.ExecuteFailsAsync(Insert(Words().With("fix", "'f'").With("fix_rejected_reason", "'why'")));
    }

    [Fact]
    public async Task Schema_HoldsAtMostOneCandidatePerCluster_Ever()
    {
        using var database = await DatabaseWithClusterAsync();
        await database.ExecuteAsync(Insert(Learned().With("status", "'rejected'")));

        await database.ExecuteFailsAsync(Insert(Learned().With("rule_id", "'other'")));
    }

    [Fact]
    public async Task Schema_HoldsOneProposedCandidatePerRuleId_ButAnyNumberDecided()
    {
        using var database = await DatabaseWithClusterAsync();
        await database.ExecuteAsync(Insert(Words().With("status", "'rejected'")) + Insert(Words().With("status", "'approved'")) + Insert(Words()));

        await database.ExecuteFailsAsync(Insert(Words()));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private static async Task<StoreDatabase> DatabaseWithClusterAsync()
    {
        var database = await StoreDatabase.CreateAsync();
        await database.ExecuteAsync(
            "INSERT INTO clusters (id, rule_statement, language, status, created_at) VALUES (1, 'r', 'typescript', 'proposed', 't');");
        return database;
    }

    private static Row Learned() => new Row().With("origin", "'learned'").With("cluster_id", "1");

    private static Row Words() => new Row().With("origin", "'words'").With("examples_json", "'[]'");

    private static Row Imported() =>
        new Row().With("origin", "'imported'").With("examples_json", "'[]'").With("source_pack", "'p'").With("source_rule", "'r'");

    private static string Insert(Row row) =>
        $"INSERT INTO rule_candidates ({Columns}) VALUES ({string.Join(", ", Columns.Split(", ").Select(row.ValueOf))});";

    private sealed class Row
    {
        private readonly Dictionary<string, string> values = new(StringComparer.Ordinal)
        {
            ["cluster_id"] = "NULL",
            ["rule_id"] = "'no-db'",
            ["summary"] = "'s'",
            ["rationale"] = "'r'",
            ["language"] = "'typescript'",
            ["files_json"] = "'[]'",
            ["check_kind"] = "'ast-grep'",
            ["check_body"] = "'{}'",
            ["fix"] = "NULL",
            ["fix_rejected_reason"] = "NULL",
            ["message"] = "'m'",
            ["examples_json"] = "NULL",
            ["source_pack"] = "NULL",
            ["source_rule"] = "NULL",
            ["backtest_json"] = "'{}'",
            ["status"] = "'proposed'",
        };

        public Row With(string column, string value)
        {
            values[column] = value;
            return this;
        }

        public string ValueOf(string column) => values[column];
    }
}
