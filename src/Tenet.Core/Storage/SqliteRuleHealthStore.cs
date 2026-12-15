using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The rule health query over <c>violations</c> and the <c>rule_local_demotions</c> table behind
/// <see cref="IRuleHealthStore"/> (R-PAT-4; ARCHITECTURE.md §5; DECISIONS W4-d). Stored times are UTC "O" text, so text
/// order is time order.
/// </summary>
public sealed class SqliteRuleHealthStore : IRuleHealthStore
{
    // Internal so a test can check its query plan reads only the covering index violations_health_groups (migration 011).
    // One break can give a hook, a pre-commit and a check row, so a group is one (rule, file, content_hash); it is a false
    // alarm when any row is marked, with the kind of its newest marked row (DECISIONS W4-f T4.10-2). After a local
    // demotion only rows after its time count (T4.10-3). Row 1 of each group is its newest marked row, or its newest row
    // when none is marked.
    internal const string HealthQuery =
        """
        WITH marked AS (
            SELECT v.rule_id, v.file, v.content_hash,
                   CASE WHEN v.status IN ('wrong', 'not_wanted', 'suppressed', 'bypassed') THEN v.status END AS kind,
                   ROW_NUMBER() OVER (
                       PARTITION BY v.rule_id, v.file, v.content_hash
                       ORDER BY v.status NOT IN ('wrong', 'not_wanted', 'suppressed', 'bypassed'), v.ts DESC, v.id DESC) AS rank
            FROM violations AS v
            LEFT JOIN rule_local_demotions AS d ON d.rule_id = v.rule_id
            WHERE v.mode IN ('warn', 'block') AND v.ts >= $since AND (d.at IS NULL OR v.ts > d.at)
        )
        SELECT rule_id, COUNT(*), SUM(kind IS 'wrong'), SUM(kind IS 'not_wanted'), SUM(kind IS 'suppressed'), SUM(kind IS 'bypassed')
        FROM marked
        WHERE rank = 1
        GROUP BY rule_id
        ORDER BY rule_id;
        """;

    private const string SelectDemotions =
        "SELECT rule_id, demoted_to, false_alarm_rate, sample, at FROM rule_local_demotions ORDER BY rule_id;";

    // R-SEC-7: an existing shadow demotion is never replaced by warn, which would raise the rule's effective mode.
    private const string Upsert =
        """
        INSERT INTO rule_local_demotions (rule_id, demoted_to, false_alarm_rate, sample, at)
        VALUES ($rule_id, $demoted_to, $false_alarm_rate, $sample, $at)
        ON CONFLICT (rule_id) DO UPDATE SET demoted_to = excluded.demoted_to, false_alarm_rate = excluded.false_alarm_rate,
            sample = excluded.sample, at = excluded.at
        WHERE excluded.demoted_to = 'shadow' OR rule_local_demotions.demoted_to = 'warn';
        """;

    private const string Delete = "DELETE FROM rule_local_demotions WHERE rule_id = $rule_id;";

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteRuleHealthStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<RuleHealth>>> ListHealthAsync(
        DateTimeOffset now, int windowDays, int minSample, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowDays, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(minSample, 1);
        return SqliteStatements.ReadAsync(
            connections,
            HealthQuery,
            [("$since", StoredTime.ToText(now.AddDays(-windowDays)))],
            reader =>
            {
                var reported = reader.GetInt32(1);
                var falseAlarms = reader.GetInt32(2) + reader.GetInt32(3) + reader.GetInt32(4) + reader.GetInt32(5);
                return new RuleHealth(
                    reader.GetString(0),
                    reported,
                    reader.GetInt32(2),
                    reader.GetInt32(3),
                    reader.GetInt32(4),
                    reader.GetInt32(5),
                    reported >= minSample ? (double)falseAlarms / reported : null,
                    windowDays);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<RuleLocalDemotion>>> ListDemotionsAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectDemotions, [], MapDemotion, cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> DemoteAsync(RuleLocalDemotion demotion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(demotion);
        if (demotion.DemotedTo is not (RuleMode.Warn or RuleMode.Shadow))
        {
            throw new ArgumentException("A local demotion lowers a rule to warn or shadow only (SPEC.md §7.12).", nameof(demotion));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(demotion.FalseAlarmRate, 0, nameof(demotion));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(demotion.FalseAlarmRate, 1, nameof(demotion));
        ArgumentOutOfRangeException.ThrowIfLessThan(demotion.Sample, 1, nameof(demotion));
        if (KeyFormat.CheckSlug(demotion.RuleId, "rule id") is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(
            connections,
            Upsert,
            [
                ("$rule_id", demotion.RuleId),
                ("$demoted_to", ColumnValues.RuleMode.ToText(demotion.DemotedTo)),
                ("$false_alarm_rate", demotion.FalseAlarmRate),
                ("$sample", demotion.Sample),
                ("$at", StoredTime.ToText(demotion.At)),
            ],
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<bool>> ClearDemotionAsync(string ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        return KeyFormat.CheckSlug(ruleId, "rule id") is { } invalid
            ? Task.FromResult(Result<bool>.Failure(invalid))
            : SqliteStatements.WriteOneAsync(connections, Delete, [("$rule_id", ruleId)], cancellationToken);
    }

    private static RuleLocalDemotion MapDemotion(SqliteDataReader reader) => new(
        reader.GetString(0),
        ColumnValues.RuleMode.FromText(reader.GetString(1)),
        reader.GetDouble(2),
        reader.GetInt32(3),
        StoredTime.FromText(reader.GetString(4)));
}
