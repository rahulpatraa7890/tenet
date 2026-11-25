using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>The <c>sessions</c> table behind <see cref="ISessionStore"/> (R-PAT-4).</summary>
public sealed class SqliteSessionStore : ISessionStore
{
    // RETURNING yields no row when the id is already stored, so the write returns null for "not added".
    private const string Insert =
        """
        INSERT INTO sessions (id, tool, model, transcript_path, started_at)
        VALUES ($id, $tool, $model, $transcript_path, $started_at)
        ON CONFLICT (id) DO NOTHING
        RETURNING 1;
        """;

    private const string SelectById =
        """
        SELECT id, tool, model, transcript_path, read_offset, started_at, ended_at, status
        FROM sessions WHERE id = $id;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteSessionStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<bool> AddAsync(NewSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        var added = await SqliteStatements.WriteAsync(
            connections,
            Insert,
            [
                ("$id", session.Id.Value),
                ("$tool", ColumnValues.AiTool.ToText(session.Tool)),
                ("$model", session.Model.Value),
                ("$transcript_path", session.TranscriptPath?.Value),
                ("$started_at", StoredTime.ToText(session.StartedAt)),
            ],
            cancellationToken).ConfigureAwait(false);

        return added is not null;
    }

    /// <inheritdoc />
    public async Task<Session?> GetAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        var sessions = await SqliteStatements.ReadAsync(connections, SelectById, [("$id", id)], Map, cancellationToken)
            .ConfigureAwait(false);
        return sessions.SingleOrDefault();
    }

    private static Session Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        ColumnValues.AiTool.FromText(reader.GetString(1)),
        reader.GetString(2),
        reader.GetStringOrNull(3),
        reader.GetInt64(4),
        StoredTime.FromText(reader.GetString(5)),
        reader.GetStringOrNull(6) is { } endedAt ? StoredTime.FromText(endedAt) : null,
        ColumnValues.SessionStatus.FromText(reader.GetString(7)));
}
