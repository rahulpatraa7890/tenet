using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>clusters</c> table, and the cluster each correction is in, behind <see cref="IClusterStore"/> (R-PAT-4).</summary>
public sealed class SqliteClusterStore : IClusterStore
{
    // A new cluster takes its first correction's language; nothing is inserted when that correction is not stored or
    // is already in a cluster.
    private const string InsertForCorrection =
        """
        INSERT INTO clusters (rule_statement, language, created_at)
        SELECT $rule_statement, language, $created_at FROM corrections WHERE id = $correction_id AND cluster_id IS NULL
        RETURNING id;
        """;

    // A correction joins one cluster, which must be open or proposed and of its language (ARCHITECTURE.md §5). A
    // correction with no statement yet (silent) takes C2's.
    private const string Join =
        """
        UPDATE corrections
        SET cluster_id = $cluster_id, rule_statement = COALESCE(rule_statement, $rule_statement)
        WHERE id = $correction_id AND cluster_id IS NULL
          AND EXISTS (
              SELECT 1 FROM clusters
              WHERE clusters.id = $cluster_id AND status IN ('open', 'proposed') AND clusters.language = corrections.language);
        """;

    // SPEC.md §7.4 (DECISIONS P2-4): corrections are independent only when they come from different sessions.
    private const string RecomputeSize =
        """
        UPDATE clusters
        SET independent_size = (SELECT COUNT(DISTINCT session_id) FROM corrections WHERE cluster_id = $cluster_id)
        WHERE id = $cluster_id
        RETURNING independent_size;
        """;

    private const string SelectStatus = "SELECT status FROM clusters WHERE id = $cluster_id;";

    private const string UpdateStatus = "UPDATE clusters SET status = $status WHERE id = $cluster_id;";

    // A cluster that has a rule candidate is closed only by the candidate store (DECISIONS P3-4).
    private const string SelectStatusWithoutCandidate =
        """
        SELECT status FROM clusters
        WHERE id = $cluster_id AND NOT EXISTS (SELECT 1 FROM rule_candidates WHERE cluster_id = $cluster_id);
        """;

    private const string Close = "UPDATE clusters SET status = $status, close_reason = $close_reason WHERE id = $cluster_id;";

    private const string Columns =
        "SELECT id, rule_statement, language, status, close_reason, independent_size, created_at FROM clusters";

    private const string SelectById = Columns + " WHERE id = $id;";

    // "O" text in UTC sorts in time order, so created_at orders as text (SPEC.md §5.7).
    private const string SelectForClustering =
        Columns
        + """
           WHERE language = $language AND status IN ('open', 'proposed')
          ORDER BY created_at DESC, id DESC
          LIMIT $limit;
          """;

    // DECISIONS P3-7 (a): the proposed clusters with no candidate, oldest first.
    private const string SelectAwaitingGeneration =
        Columns
        + """
           WHERE status = 'proposed' AND NOT EXISTS (SELECT 1 FROM rule_candidates WHERE cluster_id = clusters.id)
          ORDER BY id;
          """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteClusterStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<long?>> AddAsync(NewCluster cluster, long correctionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cluster);

        return SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                var inserted = await SqliteStatements.ScalarAsync(
                    transaction,
                    InsertForCorrection,
                    [
                        ("$rule_statement", cluster.RuleStatement.Value),
                        ("$created_at", StoredTime.ToText(cluster.CreatedAt)),
                        ("$correction_id", correctionId),
                    ],
                    cancellationToken).ConfigureAwait(false);
                if (inserted is not long clusterId)
                {
                    return Result<long?>.Success(null);
                }

                await JoinAsync(transaction, clusterId, correctionId, cluster.RuleStatement, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<long?>.Success(clusterId);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<ClusterJoin>> AddCorrectionAsync(
        long clusterId, long correctionId, Redacted<string> ruleStatement, int proposalThreshold, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleStatement);
        ArgumentOutOfRangeException.ThrowIfLessThan(proposalThreshold, 1);

        return SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                var size = await JoinAsync(transaction, clusterId, correctionId, ruleStatement, cancellationToken)
                    .ConfigureAwait(false);
                if (size is null)
                {
                    return Result<ClusterJoin>.Success(ClusterJoin.NotJoined);
                }

                var proposed = size >= proposalThreshold
                    && await ProposeAsync(transaction, clusterId, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<ClusterJoin>.Success(proposed ? ClusterJoin.JoinedAndProposed : ClusterJoin.Joined);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Cluster?>> GetAsync(long id, CancellationToken cancellationToken) =>
        SqliteStatements.ReadSingleAsync(connections, SelectById, [("$id", id)], Map, cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Cluster>>> ListForClusteringAsync(
        Redacted<string> language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(language);

        return SqliteStatements.ReadAsync(
            connections,
            SelectForClustering,
            [("$language", language.Value), ("$limit", IClusterStore.ClusteringLimit)],
            Map,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Cluster>>> ListAwaitingGenerationAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectAwaitingGeneration, [], Map, cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> CloseNotExpressibleAsync(long clusterId, CancellationToken cancellationToken) =>
        SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                if (await SqliteStatements.ScalarAsync(transaction, SelectStatusWithoutCandidate, [("$cluster_id", clusterId)], cancellationToken)
                    .ConfigureAwait(false) is not string status)
                {
                    return Result<bool>.Success(false);
                }

                var closed = ClusterLifecycle.Transition(ColumnValues.ClusterStatus.FromText(status), ClusterStatus.Closed);
                if (!closed.IsSuccess)
                {
                    return Result<bool>.Failure(closed.Error);
                }

                await SqliteStatements.ExecuteAsync(
                    transaction,
                    Close,
                    [
                        ("$status", ColumnValues.ClusterStatus.ToText(closed.Value)),
                        ("$close_reason", IClusterStore.NotExpressible),
                        ("$cluster_id", clusterId),
                    ],
                    cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<bool>.Success(true);
            },
            cancellationToken);

    // Puts the correction into the cluster and recomputes the cluster's independent size, in the caller's transaction.
    // Returns the new size, or null when the correction did not join.
    private static async Task<long?> JoinAsync(
        SqliteTransaction transaction,
        long clusterId,
        long correctionId,
        Redacted<string> ruleStatement,
        CancellationToken cancellationToken)
    {
        var joined = await SqliteStatements.ExecuteAsync(
            transaction,
            Join,
            [("$cluster_id", clusterId), ("$correction_id", correctionId), ("$rule_statement", ruleStatement.Value)],
            cancellationToken).ConfigureAwait(false) > 0;
        if (!joined)
        {
            return null;
        }

        return (long)(await SqliteStatements.ScalarAsync(transaction, RecomputeSize, [("$cluster_id", clusterId)], cancellationToken)
            .ConfigureAwait(false))!;
    }

    // Moves the cluster to proposed when its lifecycle allows it (R-PAT-8): an open cluster does; a proposed one stays
    // as it is, so a second proposal never starts (DECISIONS P2-20). True when the status changed.
    private static async Task<bool> ProposeAsync(SqliteTransaction transaction, long clusterId, CancellationToken cancellationToken)
    {
        var status = (string)(await SqliteStatements.ScalarAsync(transaction, SelectStatus, [("$cluster_id", clusterId)], cancellationToken)
            .ConfigureAwait(false))!;
        var moved = ClusterLifecycle.Transition(ColumnValues.ClusterStatus.FromText(status), ClusterStatus.Proposed);
        if (!moved.IsSuccess)
        {
            return false;
        }

        await SqliteStatements.ExecuteAsync(
            transaction,
            UpdateStatus,
            [("$status", ColumnValues.ClusterStatus.ToText(moved.Value)), ("$cluster_id", clusterId)],
            cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static Cluster Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        reader.GetString(2),
        ColumnValues.ClusterStatus.FromText(reader.GetString(3)),
        reader.GetStringOrNull(4),
        reader.GetInt32(5),
        StoredTime.FromText(reader.GetString(6)));
}
