using System.Globalization;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The model profile query over <c>violations</c> behind <see cref="IModelProfileStore"/> and
/// <see cref="IModelBreakStore"/> (R-PAT-4; ARCHITECTURE.md §5; DECISIONS W4-f T5.2-1). Stored times are UTC "O" text,
/// so text order is time order.
/// </summary>
public sealed class SqliteModelProfileStore : IModelProfileStore, IModelBreakStore
{
    private const string DayFormat = "yyyy-MM-dd";

    // The one definition of a break, shared by both queries. A break is one (model, rule_id, file, content_hash) group of
    // warn and block rows with a known model in the window (DECISIONS W4-f T5.2-2); $source null takes the rows of every
    // source, else only that source's (T5.6-b1). A false-alarm mark on any warn or block row of the (rule_id, file,
    // content_hash) group in the window, whatever its model (unknown included) and source, excludes the break from every
    // model's profile, as in rule health (T4.10-2; owner, 2026-12-18, T5.2-13). Row 1 of each group is its
    // newest row: a fix is a group whose row 1 is fixed, and the newest row 1 of a (model, rule) is its last seen time.
    // The groups are partitioned in the order of the index violations_health_groups (migration 011), which holds the
    // rule, file and content hash; model is read from the table row. The mark is looked up in the same covering index,
    // once per group row 1 (index note in ModelProfileQueryPlanTests).
    private const string GroupedRows =
        """
        WITH grouped AS (
            SELECT v.model, v.rule_id, v.file, v.content_hash, v.status, v.ts,
                   ROW_NUMBER() OVER (
                       PARTITION BY v.rule_id, v.file, v.content_hash, v.model ORDER BY v.ts DESC, v.id DESC) AS rank
            FROM violations AS v
            WHERE v.mode IN ('warn', 'block') AND v.ts >= $since AND v.model <> $unknown
              AND ($source IS NULL OR v.source = $source)
        )

        """;

    private const string FromBreaks =
        """

        FROM grouped AS g
        WHERE g.rank = 1 AND NOT EXISTS (
            SELECT 1
            FROM violations AS m
            WHERE m.rule_id = g.rule_id AND m.file = g.file AND m.content_hash = g.content_hash AND m.ts >= $since
              AND m.mode IN ('warn', 'block') AND m.status IN ('wrong', 'not_wanted', 'suppressed', 'bypassed'))

        """;

    // Both internal so a test can check their query plans.
    internal const string ProfileQuery =
        GroupedRows + "SELECT g.model, g.rule_id, COUNT(*), SUM(g.status = 'fixed'), MAX(g.ts)" + FromBreaks + "GROUP BY g.model, g.rule_id;";

    // Row 1 is a break's newest row, so its day is on or after a rule's approval day exactly when any row of it is.
    internal const string BreaksByDayQuery =
        GroupedRows + "SELECT g.model, g.rule_id, g.file, substr(g.ts, 1, 10) AS day, COUNT(*)" + FromBreaks
        + "GROUP BY g.model, g.rule_id, g.file, day;";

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
            Parameters(now, windowDays, null),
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

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ModelRuleBreaks>>> ListByDayAsync(
        DateTimeOffset now, int windowDays, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowDays, 1);
        var read = await SqliteStatements.ReadAsync(
            connections,
            BreaksByDayQuery,
            Parameters(now, windowDays, ViolationSource.Hook),
            reader => new ModelRuleBreaks(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                DateOnly.ParseExact(reader.GetString(3), DayFormat, CultureInfo.InvariantCulture),
                reader.GetInt32(4)),
            cancellationToken).ConfigureAwait(false);
        return read.IsSuccess
            ? Result<IReadOnlyList<ModelRuleBreaks>>.Success(
            [
                .. read.Value
                    .OrderBy(entry => entry.Model, StringComparer.Ordinal)
                    .ThenBy(entry => entry.RuleId, StringComparer.Ordinal)
                    .ThenBy(entry => entry.File, StringComparer.Ordinal)
                    .ThenBy(entry => entry.Day),
            ])
            : read;
    }

    private static (string, object?)[] Parameters(DateTimeOffset now, int windowDays, ViolationSource? source) =>
    [
        ("$since", StoredTime.ToText(now.AddDays(-windowDays))),
        ("$unknown", ModelName.Unknown),
        ("$source", source is { } only ? ColumnValues.ViolationSource.ToText(only) : null),
    ];
}
