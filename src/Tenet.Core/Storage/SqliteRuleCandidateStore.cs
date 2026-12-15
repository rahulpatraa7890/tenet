using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>rule_candidates</c> table behind <see cref="IRuleCandidateStore"/> (R-PAT-4; ARCHITECTURE.md §5; DECISIONS P3-4).</summary>
public sealed class SqliteRuleCandidateStore : IRuleCandidateStore
{
    private const string Columns =
        """
        SELECT id, origin, cluster_id, rule_id, summary, rationale, language, files_json, check_kind, check_body, fix,
               fix_rejected_reason, message, examples_json, source_pack, source_rule, backtest_json, status
        FROM rule_candidates
        """;

    private const string SelectById = Columns + " WHERE id = $id;";

    private const string SelectProposed = Columns + " WHERE status = 'proposed' ORDER BY id;";

    // A learned candidate comes from a proposed cluster that has no candidate yet (DECISIONS P3-4 b).
    private const string SelectClusterOpenForCandidate =
        """
        SELECT 1 FROM clusters
        WHERE id = $cluster_id AND status = 'proposed'
          AND NOT EXISTS (SELECT 1 FROM rule_candidates WHERE cluster_id = $cluster_id);
        """;

    private const string SelectProposedRuleId = "SELECT 1 FROM rule_candidates WHERE rule_id = $rule_id AND status = 'proposed';";

    private const string Insert =
        """
        INSERT INTO rule_candidates (
            origin, cluster_id, rule_id, summary, rationale, language, files_json, check_kind, check_body, fix,
            fix_rejected_reason, message, examples_json, source_pack, source_rule, backtest_json)
        VALUES (
            $origin, $cluster_id, $rule_id, $summary, $rationale, $language, $files_json, 'ast-grep', $check_body, $fix,
            $fix_rejected_reason, $message, $examples_json, $source_pack, $source_rule, $backtest_json)
        RETURNING id;
        """;

    private const string SelectStatus = "SELECT status FROM rule_candidates WHERE id = $id;";

    private const string SelectClusterId = "SELECT cluster_id FROM rule_candidates WHERE id = $id;";

    private const string SelectClusterStatus = "SELECT status FROM clusters WHERE id = $cluster_id;";

    private const string CloseCluster = "UPDATE clusters SET status = $status, close_reason = $close_reason WHERE id = $cluster_id;";

    private const string UpdateStatus = "UPDATE rule_candidates SET status = $status WHERE id = $id;";

    private const string UpdateRule =
        """
        UPDATE rule_candidates
        SET summary = $summary, rationale = $rationale, files_json = $files_json, check_body = $check_body, message = $message,
            backtest_json = $backtest_json,
            fix = CASE WHEN $dropped_fix_reason IS NULL THEN fix END,
            fix_rejected_reason = COALESCE($dropped_fix_reason, fix_rejected_reason)
        WHERE id = $id;
        """;

    private const string UpdateBacktest = "UPDATE rule_candidates SET backtest_json = $backtest_json WHERE id = $id;";

    private static readonly Error RuleIdInUse = new(
        ErrorCode.RuleIdInUse, "Another proposed rule candidate already has this rule id. Nothing was stored.");

    private static readonly Error NotProposed = new(
        ErrorCode.TransitionNotAllowed, "Only a proposed rule candidate's backtest can be replaced. Nothing was stored.");

    // DECISIONS P3-4 c: the cluster's close reason for each decision. Only decisions are keys: the lifecycle never moves
    // a candidate to proposed, so no close reason exists for it.
    private static readonly FrozenDictionary<RuleCandidateStatus, string> CloseReasons = new Dictionary<RuleCandidateStatus, string>
    {
        [RuleCandidateStatus.Approved] = "approved",
        [RuleCandidateStatus.Rejected] = "rejected",
    }.ToFrozenDictionary();

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteRuleCandidateStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<long?>> AddAsync(NewRuleCandidate candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (CheckKeys(candidate) is { } invalid)
        {
            return Task.FromResult(Result<long?>.Failure(invalid));
        }

        return SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                if (candidate.ClusterId is { } clusterId
                    && await SqliteStatements.ScalarAsync(transaction, SelectClusterOpenForCandidate, [("$cluster_id", clusterId)], cancellationToken)
                        .ConfigureAwait(false) is null)
                {
                    return Result<long?>.Success(null);
                }

                if (await SqliteStatements.ScalarAsync(transaction, SelectProposedRuleId, [("$rule_id", candidate.Rule.RuleId)], cancellationToken)
                        .ConfigureAwait(false) is not null)
                {
                    return Result<long?>.Failure(RuleIdInUse);
                }

                var id = (long)(await SqliteStatements.ScalarAsync(transaction, Insert, Parameters(candidate), cancellationToken)
                    .ConfigureAwait(false))!;
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<long?>.Success(id);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<RuleCandidate?>> GetAsync(long id, CancellationToken cancellationToken) =>
        SqliteStatements.ReadSingleAsync(connections, SelectById, [("$id", id)], Map, cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<RuleCandidate>>> ListProposedAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectProposed, [], Map, cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> TransitionAsync(long id, RuleCandidateStatus to, CancellationToken cancellationToken) =>
        SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                if (await SqliteStatements.ScalarAsync(transaction, SelectStatus, [("$id", id)], cancellationToken).ConfigureAwait(false)
                    is not string status)
                {
                    return Result<bool>.Success(false);
                }

                var moved = RuleCandidateLifecycle.Transition(ColumnValues.RuleCandidateStatus.FromText(status), to);
                if (!moved.IsSuccess)
                {
                    return Result<bool>.Failure(moved.Error);
                }

                var closed = await CloseClusterAsync(transaction, id, moved.Value, cancellationToken).ConfigureAwait(false);
                if (!closed.IsSuccess)
                {
                    return Result<bool>.Failure(closed.Error);
                }

                await SqliteStatements.ExecuteAsync(
                    transaction,
                    UpdateStatus,
                    [("$status", ColumnValues.RuleCandidateStatus.ToText(moved.Value)), ("$id", id)],
                    cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<bool>.Success(true);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> UpdateRuleAsync(long id, CandidateRuleUpdate update, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        return UpdateProposedAsync(
            id,
            UpdateRule,
            [
                ("$summary", update.Summary.Value),
                ("$rationale", update.Rationale.Value),
                ("$files_json", JsonSerializer.Serialize([.. update.Files.Select(file => file.Value)], StorageJsonContext.Default.StringArray)),
                ("$check_body", update.CheckBody.Value),
                ("$message", update.Message.Value),
                ("$backtest_json", update.BacktestJson.Value),
                ("$dropped_fix_reason", update.DroppedFixReason?.Value),
                ("$id", id),
            ],
            new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"Rule candidate {id} is no longer proposed, so it cannot be edited; nothing was changed.")),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<bool>> UpdateBacktestAsync(long id, Redacted<string> backtestJson, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(backtestJson);
        return UpdateProposedAsync(id, UpdateBacktest, [("$backtest_json", backtestJson.Value), ("$id", id)], NotProposed, cancellationToken);
    }

    // One UPDATE of a candidate, in a transaction that reads its status inside it: false when no such candidate is stored,
    // notProposed (and nothing changes) when it is no longer proposed.
    private Task<Result<bool>> UpdateProposedAsync(
        long id, string statement, IReadOnlyList<(string Name, object? Value)> parameters, Error notProposed, CancellationToken cancellationToken) =>
        SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                if (await SqliteStatements.ScalarAsync(transaction, SelectStatus, [("$id", id)], cancellationToken).ConfigureAwait(false)
                    is not string status)
                {
                    return Result<bool>.Success(false);
                }

                if (ColumnValues.RuleCandidateStatus.FromText(status) != RuleCandidateStatus.Proposed)
                {
                    return Result<bool>.Failure(notProposed);
                }

                await SqliteStatements.ExecuteAsync(transaction, statement, parameters, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<bool>.Success(true);
            },
            cancellationToken);

    // DECISIONS P3-4 c: deciding a learned candidate closes its cluster, through the cluster's own lifecycle, with the
    // decision's close reason (CloseReasons) as the cluster's close reason. Other origins have no
    // cluster. Runs in the caller's transaction, which is not committed when this fails.
    private static async Task<Result> CloseClusterAsync(
        SqliteTransaction transaction, long candidateId, RuleCandidateStatus decision, CancellationToken cancellationToken)
    {
        if (await SqliteStatements.ScalarAsync(transaction, SelectClusterId, [("$id", candidateId)], cancellationToken).ConfigureAwait(false)
            is not long clusterId)
        {
            return Result.Success();
        }

        var status = (string)(await SqliteStatements.ScalarAsync(transaction, SelectClusterStatus, [("$cluster_id", clusterId)], cancellationToken)
            .ConfigureAwait(false))!;
        var closed = ClusterLifecycle.Transition(ColumnValues.ClusterStatus.FromText(status), ClusterStatus.Closed);
        if (!closed.IsSuccess)
        {
            return Result.Failure(closed.Error);
        }

        await SqliteStatements.ExecuteAsync(
            transaction,
            CloseCluster,
            [
                ("$status", ColumnValues.ClusterStatus.ToText(closed.Value)),
                ("$close_reason", CloseReasons[decision]),
                ("$cluster_id", clusterId),
            ],
            cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private static Error? CheckKeys(NewRuleCandidate candidate) =>
        KeyFormat.CheckSlug(candidate.Rule.RuleId, "rule id")
        ?? KeyFormat.CheckSlug(candidate.SourcePack, "pack name")
        ?? KeyFormat.CheckSlug(candidate.SourceRule, "source rule id")
        ?? KeyFormat.CheckLanguage(candidate.Rule.Language);

    private static IReadOnlyList<(string Name, object? Value)> Parameters(NewRuleCandidate candidate)
    {
        var rule = candidate.Rule;
        return
        [
            ("$origin", ColumnValues.RuleCandidateOrigin.ToText(candidate.Origin)),
            ("$cluster_id", candidate.ClusterId),
            ("$rule_id", rule.RuleId),
            ("$summary", rule.Summary.Value),
            ("$rationale", rule.Rationale.Value),
            ("$language", rule.Language),
            ("$files_json", JsonSerializer.Serialize([.. rule.Files.Select(file => file.Value)], StorageJsonContext.Default.StringArray)),
            ("$check_body", rule.CheckBody.Value),
            ("$fix", rule.Fix?.Value),
            ("$fix_rejected_reason", rule.FixRejectedReason?.Value),
            ("$message", rule.Message.Value),
            ("$examples_json", candidate.Origin == RuleCandidateOrigin.Learned ? null : ExamplesJson(candidate.Examples)),
            ("$source_pack", candidate.SourcePack),
            ("$source_rule", candidate.SourceRule),
            ("$backtest_json", candidate.BacktestJson.Value),
        ];
    }

    private static string ExamplesJson(IReadOnlyList<NewCandidateExample> examples) =>
        JsonSerializer.Serialize(
            [
                .. examples.Select(example => new StoredCandidateExample(
                    ColumnValues.CandidateExampleKind.ToText(example.Kind),
                    example.Code.Value,
                    ColumnValues.CandidateExampleSource.ToText(example.Source))),
            ],
            StorageJsonContext.Default.StoredCandidateExampleArray);

    private static RuleCandidate Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        ColumnValues.RuleCandidateOrigin.FromText(reader.GetString(1)),
        reader.IsDBNull(2) ? null : reader.GetInt64(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetString(6),
        Deserialize(reader.GetString(7), StorageJsonContext.Default.StringArray),
        reader.GetString(8),
        reader.GetString(9),
        reader.GetStringOrNull(10),
        reader.GetStringOrNull(11),
        reader.GetString(12),
        reader.GetStringOrNull(13) is { } examples ? ReadExamples(examples) : [],
        reader.GetStringOrNull(14),
        reader.GetStringOrNull(15),
        reader.GetString(16),
        ColumnValues.RuleCandidateStatus.FromText(reader.GetString(17)));

    private static CandidateExample[] ReadExamples(string json) =>
    [
        .. Deserialize(json, StorageJsonContext.Default.StoredCandidateExampleArray).Select(example => new CandidateExample(
            ColumnValues.CandidateExampleKind.FromText(example.Kind),
            example.Code,
            ColumnValues.CandidateExampleSource.FromText(example.Source))),
    ];

    // Only this store writes these columns, so JSON it cannot read is a bug, like an unknown enum text (EnumColumn).
    private static T[] Deserialize<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T[]> type) =>
        JsonSerializer.Deserialize(json, type) ?? throw new InvalidOperationException("The database holds a JSON column of an unexpected form.");
}
