using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>corrections</c> table behind <see cref="ICorrectionStore"/> (R-PAT-4).</summary>
public sealed class SqliteCorrectionStore : ICorrectionStore
{
    // The unique key (source, evidence_ref) makes a correction found again a no-op (ARCHITECTURE.md §5).
    private const string Insert =
        """
        INSERT INTO corrections
            (source, session_id, model, commit_sha, file, language, ts, "before", "after", rule_statement, evidence_ref)
        VALUES
            ($source, $session_id, $model, $commit_sha, $file, $language, $ts, $before, $after, $rule_statement, $evidence_ref)
        ON CONFLICT DO NOTHING
        RETURNING 1;
        """;

    private const string Columns =
        """
        SELECT id, source, session_id, model, commit_sha, file, language, ts, "before", "after", rule_statement,
               cluster_id, evidence_ref
        FROM corrections
        """;

    private const string SelectByEvidence = Columns + " WHERE source = $source AND evidence_ref = $evidence_ref;";

    private const string SelectUnclustered = Columns + " WHERE cluster_id IS NULL ORDER BY id;";

    private const string SelectByCluster = Columns + " WHERE cluster_id = $cluster_id ORDER BY id;";

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteCorrectionStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> AddAsync(NewCorrection correction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(correction);
        var evidence = correction.Evidence;
        if (evidence.Source == CorrectionSource.SilentGit && correction.After is null)
        {
            throw new ArgumentException("A silent correction always has the committed text as its after.", nameof(correction));
        }

        if (evidence.Source == CorrectionSource.Chat && string.IsNullOrEmpty(correction.RuleStatement?.Value))
        {
            throw new ArgumentException("A chat correction always has the rule statement C1 gave (SPEC.md §7.3).", nameof(correction));
        }

        if ((KeyFormat.CheckSessionId(evidence.SessionId) ?? KeyFormat.CheckHexDigest(evidence.CommitSha, "commit sha")) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(
            connections,
            Insert,
            [
                ("$source", ColumnValues.CorrectionSource.ToText(evidence.Source)),
                ("$session_id", evidence.SessionId),
                ("$model", correction.Model.Value),
                ("$commit_sha", evidence.CommitSha),
                ("$file", correction.File.Value),
                ("$language", correction.Language.Value),
                ("$ts", StoredTime.ToText(correction.Timestamp)),
                ("$before", correction.Before.Value),
                ("$after", correction.After?.Value),
                ("$rule_statement", correction.RuleStatement?.Value),
                ("$evidence_ref", evidence.Value),
            ],
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Correction?>> GetAsync(EvidenceRef evidence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        return SqliteStatements.ReadSingleAsync(
            connections,
            SelectByEvidence,
            [("$source", ColumnValues.CorrectionSource.ToText(evidence.Source)), ("$evidence_ref", evidence.Value)],
            Map,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Correction>>> ListUnclusteredAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectUnclustered, [], Map, cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Correction>>> ListByClusterAsync(long clusterId, CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectByCluster, [("$cluster_id", clusterId)], Map, cancellationToken);

    private static Correction Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        ColumnValues.CorrectionSource.FromText(reader.GetString(1)),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetStringOrNull(4),
        reader.GetString(5),
        reader.GetString(6),
        StoredTime.FromText(reader.GetString(7)),
        reader.GetString(8),
        reader.GetStringOrNull(9),
        reader.GetStringOrNull(10),
        reader.IsDBNull(11) ? null : reader.GetInt64(11),
        reader.GetString(12));
}
