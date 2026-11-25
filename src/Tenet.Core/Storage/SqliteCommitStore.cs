using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>The <c>commits</c> table behind <see cref="ICommitStore"/> (R-PAT-4).</summary>
public sealed class SqliteCommitStore : ICommitStore
{
    // RETURNING yields no row when the sha is already stored, so the write returns null for "not added".
    private const string Insert =
        """
        INSERT INTO commits (sha, patch_id, ts, author, message, files_json)
        VALUES ($sha, $patch_id, $ts, $author, $message, $files_json)
        ON CONFLICT (sha) DO NOTHING
        RETURNING 1;
        """;

    private const string SelectBySha =
        """
        SELECT sha, patch_id, ts, author, message, files_json
        FROM commits WHERE sha = $sha;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteCommitStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<bool> AddAsync(NewCommit commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);

        string[] files = [.. commit.Files.Select(file => file.Value)];
        var added = await SqliteStatements.WriteAsync(
            connections,
            Insert,
            [
                ("$sha", commit.Sha.Value),
                ("$patch_id", commit.PatchId.Value),
                ("$ts", StoredTime.ToText(commit.Timestamp)),
                ("$author", commit.Author.Value),
                ("$message", commit.Message.Value),
                ("$files_json", JsonSerializer.Serialize(files, StorageJsonContext.Default.StringArray)),
            ],
            cancellationToken).ConfigureAwait(false);

        return added is not null;
    }

    /// <inheritdoc />
    public async Task<Commit?> GetAsync(string sha, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sha);

        var commits = await SqliteStatements.ReadAsync(connections, SelectBySha, [("$sha", sha)], Map, cancellationToken)
            .ConfigureAwait(false);
        return commits.SingleOrDefault();
    }

    private static Commit Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        StoredTime.FromText(reader.GetString(2)),
        reader.GetString(3),
        reader.GetString(4),
        JsonSerializer.Deserialize(reader.GetString(5), StorageJsonContext.Default.StringArray) ?? []);
}
