using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>sessions</c> table behind <see cref="ISessionStore"/> (R-PAT-4).</summary>
public sealed class SqliteSessionStore : ISessionStore
{
    private const string Insert =
        """
        INSERT INTO sessions (id, tool, model, transcript_path, started_at)
        VALUES ($id, $tool, $model, $transcript_path, $started_at)
        ON CONFLICT DO NOTHING
        RETURNING 1;
        """;

    private const string SelectById =
        """
        SELECT id, tool, model, transcript_path, read_offset, started_at, ended_at, status
        FROM sessions WHERE id = $id;
        """;

    // Changes a row only when the flag is still 0, so of several parallel calls exactly one sees a change.
    private const string NoteMissing =
        """
        UPDATE sessions SET transcript_missing_noted = 1
        WHERE id = $id AND transcript_missing_noted = 0;
        """;

    private const string UpdateState =
        """
        UPDATE sessions SET model = $model, status = $status, ended_at = $ended_at
        WHERE id = $id;
        """;

    private const string SelectWithTranscript =
        """
        SELECT id, tool, model, transcript_path, read_offset, started_at, ended_at, status
        FROM sessions WHERE transcript_path IS NOT NULL ORDER BY started_at, id;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteSessionStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> AddAsync(NewSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if ((KeyFormat.CheckSessionId(session.Id) ?? KeyFormat.CheckTranscriptPath(session.TranscriptPath)) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(
            connections,
            Insert,
            [
                ("$id", session.Id),
                ("$tool", ColumnValues.AiTool.ToText(session.Tool)),
                ("$model", session.Model.Value),
                ("$transcript_path", session.TranscriptPath),
                ("$started_at", StoredTime.ToText(session.StartedAt)),
            ],
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Session?>> GetAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        return SqliteStatements.ReadSingleAsync(connections, SelectById, [("$id", id)], Map, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<bool>> NoteTranscriptMissingAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        if (KeyFormat.CheckSessionId(sessionId) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(connections, NoteMissing, [("$id", sessionId)], cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<bool>> UpdateStateAsync(
        string sessionId,
        Redacted<string> model,
        SessionStatus status,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        ArgumentNullException.ThrowIfNull(model);
        if (KeyFormat.CheckSessionId(sessionId) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(
            connections,
            UpdateState,
            [
                ("$id", sessionId),
                ("$model", model.Value),
                ("$status", ColumnValues.SessionStatus.ToText(status)),
                ("$ended_at", status == SessionStatus.Ended ? StoredTime.ToText(at) : null),
            ],
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Session>>> ListWithTranscriptAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectWithTranscript, [], Map, cancellationToken);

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
