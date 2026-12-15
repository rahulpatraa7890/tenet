using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The model profile query over <c>violations</c> behind <see cref="IModelProfileStore"/> (R-PAT-4; ARCHITECTURE.md §5;
/// DECISIONS W4-f T5.2-1). Stored times are UTC "O" text, so text order is time order.
/// </summary>
public sealed class SqliteModelProfileStore : IModelProfileStore
{
    // Internal so a test can check its query plan. A break is one (model, rule_id, file, content_hash) group of warn and
    // block rows with a known model in the window; a group with any marked row is a false alarm, as in rule health
    // (DECISIONS W4-f T4.10-2, T5.2-2). Row 1 of each group is its newest row: a fix is a group whose row 1 is fixed, and
    // the newest row 1 of a (model, rule) is its last seen time. The groups are partitioned in the order of the index
    // violations_health_groups (migration 011), which holds the rule, file and content hash; model is read from the
    // table row (index note in ModelProfileQueryPlanTests).
    internal const string ProfileQuery =
        """
        WITH grouped AS (
            SELECT v.model, v.rule_id, v.status, v.ts,
                   MAX(v.status IN ('wrong', 'not_wanted', 'suppressed', 'bypassed')) OVER (
                       newest ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING) AS marked,
                   ROW_NUMBER() OVER newest AS rank
            FROM violations AS v
            WHERE v.mode IN ('warn', 'block') AND v.ts >= $since AND v.model <> $unknown
            WINDOW newest AS (PARTITION BY v.rule_id, v.file, v.content_hash, v.model ORDER BY v.ts DESC, v.id DESC)
        )
        SELECT model, rule_id, COUNT(*), SUM(status = 'fixed'), MAX(ts)
        FROM grouped
        WHERE rank = 1 AND marked = 0
        GROUP BY model, rule_id;
        """;

    private static readonly Comparison<ModelRuleProfile> Ordinal = (left, right) =>
        string.CompareOrdinal(left.Model, right.Model) is var byModel and not 0 ? byModel : string.CompareOrdinal(left.RuleId, right.RuleId);

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteModelProfileStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ModelRuleProfile>>> ListAsync(
        DateTimeOffset now, int windowDays, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowDays, 1);
        var read = await SqliteStatements.ReadAsync(
            connections,
            ProfileQuery,
            [("$since", StoredTime.ToText(now.AddDays(-windowDays))), ("$unknown", ModelName.Unknown)],
            reader => new ModelRuleProfile(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                StoredTime.FromText(reader.GetString(4))),
            cancellationToken).ConfigureAwait(false);
        if (!read.IsSuccess)
        {
            return read;
        }

        // SQLite compares UTF-8 bytes, which differs from UTF-16 ordinal order above U+FFFF, so the order is set here.
        var profiles = read.Value.ToList();
        profiles.Sort(Ordinal);
        return Result<IReadOnlyList<ModelRuleProfile>>.Success(profiles);
    }
}
