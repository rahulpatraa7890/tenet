using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>commits</c> table behind <see cref="ICommitStore"/> and <see cref="ICommitScanStore"/> (R-PAT-4).</summary>
public sealed class SqliteCommitStore : ICommitStore, ICommitScanStore
{
    // SPEC.md §7.1: a patch id already present is not recorded again. It is checked in the same statement as the insert,
    // so two writers cannot both store it. A NULL patch id (merge, empty commit) equals nothing: only the sha decides.
    private const string Insert =
        """
        INSERT INTO commits (sha, patch_id, ts, author, message, files_json)
        SELECT $sha, $patch_id, $ts, $author, $message, $files_json
        WHERE NOT EXISTS (SELECT 1 FROM commits WHERE patch_id = $patch_id)
        ON CONFLICT DO NOTHING
        RETURNING 1;
        """;

    private const string SelectBySha =
        """
        SELECT sha, patch_id, ts, author, message, files_json
        FROM commits WHERE sha = $sha;
        """;

    private const string Count = "SELECT COUNT(*) FROM commits;";

    // Oldest first; times are fixed-width UTC "O" text, so they sort in time order.
    private const string SelectUnscanned =
        """
        SELECT sha, patch_id, ts, author, message, files_json
        FROM commits WHERE corrections_scanned_at IS NULL ORDER BY ts, sha;
        """;

    private const string SelectPatchScanned =
        """
        SELECT EXISTS (SELECT 1 FROM commits
                       WHERE patch_id = $patch_id AND sha <> $sha AND corrections_scanned_at IS NOT NULL);
        """;

    // An edit already matched to a commit keeps it (SPEC.md §7.2: matched once).
    private const string MatchAiEdit =
        "UPDATE ai_edits SET matched_commit_sha = $sha WHERE id = $id AND matched_commit_sha IS NULL;";

    private const string MarkScanned = "UPDATE commits SET corrections_scanned_at = $at WHERE sha = $sha;";

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteCommitStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> AddAsync(NewCommit commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        if ((KeyFormat.CheckHexDigest(commit.Sha, "commit sha") ?? KeyFormat.CheckHexDigest(commit.PatchId, "patch id")) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        string[] files = [.. commit.Files.Select(file => file.Value)];
        return SqliteStatements.WriteOneAsync(
            connections,
            Insert,
            [
                ("$sha", commit.Sha),
                ("$patch_id", commit.PatchId),
                ("$ts", StoredTime.ToText(commit.Timestamp)),
                ("$author", commit.Author.Value),
                ("$message", commit.Message.Value),
                ("$files_json", JsonSerializer.Serialize(files, StorageJsonContext.Default.StringArray)),
            ],
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Commit?>> GetAsync(string sha, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sha);

        return SqliteStatements.ReadSingleAsync(connections, SelectBySha, [("$sha", sha)], Map, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<long>> GetCountAsync(CancellationToken cancellationToken)
    {
        var rows = await SqliteStatements.ReadAsync(connections, Count, [], reader => reader.GetInt64(0), cancellationToken)
            .ConfigureAwait(false);
        return rows.IsSuccess ? Result<long>.Success(rows.Value.Single()) : Result<long>.Failure(rows.Error);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Commit>>> ListUnscannedAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectUnscanned, [], Map, cancellationToken);

    /// <inheritdoc />
    public async Task<Result<bool>> IsPatchScannedAsync(string patchId, string exceptSha, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patchId);
        ArgumentNullException.ThrowIfNull(exceptSha);

        var rows = await SqliteStatements.ReadAsync(
            connections,
            SelectPatchScanned,
            [("$patch_id", patchId), ("$sha", exceptSha)],
            reader => reader.GetInt64(0) != 0,
            cancellationToken).ConfigureAwait(false);
        return rows.IsSuccess ? Result<bool>.Success(rows.Value.Single()) : Result<bool>.Failure(rows.Error);
    }

    /// <inheritdoc />
    public Task<Result<bool>> MarkScannedAsync(
        string sha, DateTimeOffset scannedAt, IReadOnlyList<long> matchedAiEditIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(matchedAiEditIds);
        if (KeyFormat.CheckHexDigest(sha, "commit sha") is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                foreach (var id in matchedAiEditIds)
                {
                    await SqliteStatements.ExecuteAsync(transaction, MatchAiEdit, [("$sha", sha), ("$id", id)], cancellationToken)
                        .ConfigureAwait(false);
                }

                var marked = await SqliteStatements.ExecuteAsync(
                    transaction, MarkScanned, [("$sha", sha), ("$at", StoredTime.ToText(scannedAt))], cancellationToken)
                    .ConfigureAwait(false) > 0;
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<bool>.Success(marked);
            },
            cancellationToken);
    }

    private static Commit Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetStringOrNull(1),
        StoredTime.FromText(reader.GetString(2)),
        reader.GetString(3),
        reader.GetString(4),
        JsonSerializer.Deserialize(reader.GetString(5), StorageJsonContext.Default.StringArray) ?? []);
}
