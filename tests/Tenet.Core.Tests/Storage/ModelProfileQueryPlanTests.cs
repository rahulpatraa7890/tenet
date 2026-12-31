using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Index note (SPEC.md §7.9; DECISIONS W4-f T5.2-1): the profile query reads the warn and block rows of the window and
// groups them by (rule_id, file, content_hash, model). It walks the index violations_health_groups of migration 011,
// whose leading columns are the rule, file and content hash and which holds ts, mode and status, so the groups come
// in index order and no temporary b-tree sorts the whole table (only each group's few rows are ordered by model and
// time); the model column is read from the table row. Whether any row of a (rule_id, file, content_hash) group is marked,
// whatever its model (DECISIONS T5.2-13), is a search of the same covering index per group. The query before T5.2-13,
// without that search, was measured once on 100,000 rows (debug build, one developer machine): about 2.3 s, against
// 0.6 s for the covering health query; the current query was not measured again. A covering index with model would need
// a new migration and is not part of T5.2 (reported to the owner). The plan is asserted, not a wall-clock limit,
// because CI machines are noisy.
public sealed class ModelProfileQueryPlanTests
{
    private const int Rows = 100_000;

    private static CancellationToken Token => StoreDatabase.Token;

    [Fact]
    public Task FR13_TheProfileQuery_On100kRows_WalksTheHealthGroupsIndex_WithoutATableSort() =>
        AssertWalksTheHealthGroupsIndexAsync(SqliteModelProfileStore.ProfileQuery, null);

    // The scorecard's breaks (SPEC.md §7.21) share the profile query's rows, so they are read the same way.
    [Fact]
    public Task FR26_TheBreaksByDayQuery_On100kRows_WalksTheHealthGroupsIndex_WithoutATableSort() =>
        AssertWalksTheHealthGroupsIndexAsync(SqliteModelProfileStore.BreaksByDayQuery, "hook");

    private static async Task AssertWalksTheHealthGroupsIndexAsync(string query, string? source)
    {
        using var database = await StoreDatabase.CreateAsync();
        await FillAsync(database);

        var plan = await PlanAsync(database, query, source);

        Assert.Contains(plan, step => step.StartsWith("SCAN v USING INDEX violations_health_groups", StringComparison.Ordinal));
        Assert.Contains(plan, step => step.StartsWith("SEARCH m USING COVERING INDEX violations_health_groups", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, step => step.StartsWith("SCAN m", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, step => step.Contains("violations_key", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, step => step.StartsWith("SCAN v", StringComparison.Ordinal) && !step.Contains("INDEX", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, step => step.StartsWith("USE TEMP B-TREE FOR ORDER BY", StringComparison.Ordinal));
    }

    private static async Task<List<string>> PlanAsync(StoreDatabase database, string query, string? source)
    {
        var plan = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + query;
        command.Parameters.AddWithValue("$since", "2026-11-14T12:00:00.0000000+00:00");
        command.Parameters.AddWithValue("$unknown", ModelName.Unknown);
        command.Parameters.AddWithValue("$source", (object?)source ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            plan.Add(reader.GetString(3));
        }

        return plan;
    }

    // 50 rules, 200 files, four models (one of them unknown), a few rows per break, spread over 60 days.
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
                   CASE (i / 3) % 4 WHEN 0 THEN 'unknown' ELSE 'model-' || ((i / 3) % 4) END,
                   NULL,
                   CASE i % 3 WHEN 0 THEN 'hook' WHEN 1 THEN 'pre-commit' ELSE 'check' END,
                   NULL,
                   'src/f' || ((i / 50) % 200) || '.ts',
                   1 + i % 500,
                   printf('%064x', i / 3),
                   i,
                   strftime('%Y-%m-%dT%H:%M:%S.0000000+00:00', '2026-12-14 12:00:00', '-' || (i % 60) || ' days'),
                   CASE i % 11 WHEN 0 THEN 'wrong' WHEN 1 THEN 'fixed' ELSE 'open' END,
                   NULL
            FROM n;
            """;
        Assert.Equal(Rows, await command.ExecuteNonQueryAsync(Token));
    }
}
