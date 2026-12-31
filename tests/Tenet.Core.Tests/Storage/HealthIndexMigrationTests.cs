using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Migration 011 (DECISIONS T4.10-r1): the index violations_health_groups serves the rule health query of SPEC.md §7.12
// (its ts window and its grouping by rule, file and content hash), and the unused violations_health is dropped. The
// plan is asserted on about 100,000 rows, not a wall-clock limit, because CI machines are noisy.
public sealed class HealthIndexMigrationTests
{
    private const int Rows = 100_000;

    private static CancellationToken Token => StoreDatabase.Token;

    [Fact]
    public void TheHealthIndexMigration_IsEmbedded_AfterTheViolationsMigration()
    {
        var names = TenetMigrations.CreateReader().Read().Select(migration => migration.Name).ToList();

        Assert.True(names.IndexOf("violations_health_groups") > names.IndexOf("violations"), string.Join(", ", names));
    }

    [Fact]
    public async Task TheOldHealthIndex_IsDropped_AndTheNewOneExists()
    {
        using var database = await StoreDatabase.CreateAsync();

        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'violations_health';"));
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'violations_health_groups';"));
    }

    // On 100,000 rows of 50 rules, the query reads only the new index, in group order: no row of the table is looked up
    // and no temporary b-tree sorts the whole table for the grouping (only each group's few rows are ordered).
    [Fact]
    public async Task TheHealthQuery_On100kRows_ReadsOnlyTheHealthIndex_InGroupOrder()
    {
        using var database = await StoreDatabase.CreateAsync();
        await FillAsync(database);

        var plan = await PlanAsync(database);

        Assert.Contains("SCAN v USING COVERING INDEX violations_health_groups", plan);
        Assert.DoesNotContain(plan, step => step.Contains("violations_key", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, step => step.StartsWith("USE TEMP B-TREE FOR ORDER BY", StringComparison.Ordinal));
    }

    private static async Task<List<string>> PlanAsync(StoreDatabase database)
    {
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

        return plan;
    }

    // 50 rules, 200 files, a few rows per break (as hooks, pre-commit and check would leave), spread over 60 days.
    private static async Task FillAsync(StoreDatabase database)
    {
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM n WHERE i < {Rows - 1})
            INSERT INTO violations (rule_id, mode, model, tool, source, session_id, file, line, content_hash, occurrence, ts, status, reason)
            SELECT 'rule-' || (i % 50),
                   CASE i % 7 WHEN 0 THEN 'shadow' WHEN 1 THEN 'block' ELSE 'warn' END,
                   'm', NULL,
                   CASE i % 3 WHEN 0 THEN 'hook' WHEN 1 THEN 'pre-commit' ELSE 'check' END,
                   NULL,
                   'src/f' || ((i / 50) % 200) || '.ts',
                   1 + i % 500,
                   printf('%064x', i / 3),
                   i,
                   strftime('%Y-%m-%dT%H:%M:%S.0000000+00:00', '2026-12-14 12:00:00', '-' || (i % 60) || ' days'),
                   CASE i % 11 WHEN 0 THEN 'wrong' WHEN 1 THEN 'not_wanted' ELSE 'open' END,
                   NULL
            FROM n;
            """;
        Assert.Equal(Rows, await command.ExecuteNonQueryAsync(Token));
    }
}
