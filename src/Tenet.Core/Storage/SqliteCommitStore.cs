using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>commits</c> table behind <see cref="ICommitStore"/> (R-PAT-4).</summary>
public sealed class SqliteCommitStore : ICommitStore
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

    private static Commit Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetStringOrNull(1),
        StoredTime.FromText(reader.GetString(2)),
        reader.GetString(3),
        reader.GetString(4),
        JsonSerializer.Deserialize(reader.GetString(5), StorageJsonContext.Default.StringArray) ?? []);
}
