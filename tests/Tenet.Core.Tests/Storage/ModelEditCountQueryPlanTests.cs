using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// Index note (SPEC.md §7.21): no index of ai_edits holds its time, source or model, so the scorecard's count reads the
// table once, looks up each row's session by its primary key and groups in a temporary b-tree. Measured outside the
// suite on 100,000 rows of 2 KB text (one developer machine): about 1.2 s, against 0.1 s with a covering index (source,
// ts, model, file). Such an index would need a new migration and an owner decision (DECISIONS T5.6-a6). The plan is
// asserted, not a wall-clock limit, because CI machines are noisy.
public sealed class ModelEditCountQueryPlanTests
{
    private const int Rows = 100_000;

    private static CancellationToken Token => StoreDatabase.Token;

    [Fact]
    public async Task FR26_TheEditCount_On100kRows_ReadsTheTableOnce()
    {
        using var database = await StoreDatabase.CreateAsync();
        await FillAsync(database);

        var plan = await PlanAsync(database);
        var counted = await new SqliteModelEditCountStore(database.Connections)
            .ListLiveAsync(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero), 30, Token);

        Assert.Equal(["SCAN e", "SEARCH s USING INDEX sqlite_autoindex_sessions_1 (id=?)", "USE TEMP B-TREE FOR GROUP BY"], plan);
        // Of 60 days 0 … 30 are in the window; one row in seven is history and one model in four unknown.
        Assert.Equal(ExpectedLiveKnownInWindow(), counted.Value.Sum(count => count.Edits));
    }

    private static int ExpectedLiveKnownInWindow() =>
        Enumerable.Range(0, Rows).Count(i => i % 60 <= 30 && i % 7 != 0 && i / 60 % 4 != 0);

    private static async Task<List<string>> PlanAsync(StoreDatabase database)
    {
        var plan = new List<string>();
        await using var connection = await database.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + SqliteModelEditCountStore.CountQuery;
        command.Parameters.AddWithValue("$since", "2026-11-14T12:00:00.0000000+00:00");
        command.Parameters.AddWithValue("$source", "live");
        command.Parameters.AddWithValue("$unknown", ModelName.Unknown);
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            plan.Add(reader.GetString(3));
        }

        return plan;
    }

    // 300 files, four models (one of them unknown), one row in seven from history, spread over 60 days, 2 KB of text each.
    private static async Task FillAsync(StoreDatabase database)
    {
        await database.ExecuteAsync(
            $"INSERT INTO sessions (id, tool, model, started_at) VALUES ('{TestKeys.Session1}', 'claude-code', 'm', '2026-01-01T00:00:00.0000000+00:00');");
        await database.ExecuteAsync(
            $"""
            WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM n WHERE i < {Rows - 1})
            INSERT INTO ai_edits (session_id, line_offset, seq, model, file, before_hash, after_text, ts, source)
            SELECT '{TestKeys.Session1}', i, 0,
                   CASE (i / 60) % 4 WHEN 0 THEN 'unknown' ELSE 'model-' || ((i / 60) % 4) END,
                   'src/f' || (i % 300) || '.ts',
                   NULL,
                   printf('%.2000c', 'x'),
                   strftime('%Y-%m-%dT%H:%M:%S.0000000+00:00', '2026-12-14 12:00:00', '-' || (i % 60) || ' days'),
                   CASE i % 7 WHEN 0 THEN 'history' ELSE 'live' END
            FROM n;
            """);
    }
}
