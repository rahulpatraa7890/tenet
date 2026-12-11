using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>events</c> table behind <see cref="IEventStore"/> and <see cref="IChatScanStore"/> (R-PAT-4).</summary>
public sealed class SqliteEventStore : IEventStore, IChatScanStore
{
    // The unique key (session_id, line_offset, seq) makes a re-read line a no-op (SPEC.md §7.1 step 4). Also used by
    // SqliteCaptureBatchStore, so the events table is written by one statement.
    internal const string Insert =
        """
        INSERT INTO events (session_id, line_offset, seq, ts, kind, file, payload_json)
        VALUES ($session_id, $line_offset, $seq, $ts, $kind, $file, $payload_json)
        ON CONFLICT DO NOTHING
        RETURNING 1;
        """;

    private const string SelectBySession =
        """
        SELECT id, session_id, line_offset, seq, ts, kind, file, payload_json
        FROM events WHERE session_id = $session_id ORDER BY id;
        """;

    private const string SelectSessionsWithUnjudged =
        """
        SELECT session_id FROM events WHERE kind = 'user_msg' AND chat_scanned_at IS NULL
        GROUP BY session_id ORDER BY MIN(id);
        """;

    // A payload that is not JSON, or has no string text, reads as empty text, so the message is still judged once.
    private const string SelectUnjudged =
        """
        SELECT id, session_id, line_offset, seq, ts,
               CASE WHEN json_valid(payload_json) AND json_type(payload_json, '$.text') = 'text'
                    THEN json_extract(payload_json, '$.text') ELSE '' END
        FROM events WHERE session_id = $session_id AND kind = 'user_msg' AND chat_scanned_at IS NULL
        ORDER BY line_offset, seq;
        """;

    // DECISIONS P2-2a: ai_edits keeps only before_hash, so the replaced text comes from the edit event's payload, joined
    // on the shared key; a missing replace_all reads as false (P2-2c).
    private const string SelectSessionAiEdits =
        """
        SELECT a.id, a.session_id, a.line_offset, a.seq, a.model, a.file, a.before_hash, a.after_text, a.ts, a.source,
               json_extract(e.payload_json, '$.replaced'),
               COALESCE(json_extract(e.payload_json, '$.replace_all'), 0)
        FROM ai_edits a
        JOIN events e ON e.session_id = a.session_id AND e.line_offset = a.line_offset AND e.seq = a.seq
        WHERE a.session_id = $session_id AND e.kind = 'edit' AND json_valid(e.payload_json)
        ORDER BY a.line_offset, a.seq;
        """;

    private const string MarkJudged =
        "UPDATE events SET chat_scanned_at = $at WHERE id = $id AND kind = 'user_msg' AND chat_scanned_at IS NULL;";

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteEventStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> AddAsync(NewEvent newEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(newEvent);
        if (KeyFormat.CheckSessionId(newEvent.SessionId) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(connections, Insert, Parameters(newEvent), cancellationToken);
    }

    /// <summary>The parameters of <see cref="Insert"/> for <paramref name="newEvent"/>.</summary>
    internal static (string Name, object? Value)[] Parameters(NewEvent newEvent) =>
    [
        ("$session_id", newEvent.SessionId),
        ("$line_offset", newEvent.LineOffset),
        ("$seq", newEvent.Seq),
        ("$ts", StoredTime.ToText(newEvent.Timestamp)),
        ("$kind", ColumnValues.EventKind.ToText(newEvent.Kind)),
        ("$file", newEvent.File?.Value),
        ("$payload_json", newEvent.PayloadJson.Value),
    ];

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Event>>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        return SqliteStatements.ReadAsync(
            connections, SelectBySession, [("$session_id", sessionId)], Map, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<string>>> ListSessionsWithUnjudgedAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(connections, SelectSessionsWithUnjudged, [], reader => reader.GetString(0), cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<ChatUserMessage>>> ListUnjudgedAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        return SqliteStatements.ReadAsync(
            connections,
            SelectUnjudged,
            [("$session_id", sessionId)],
            reader => new ChatUserMessage(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetInt32(3),
                StoredTime.FromText(reader.GetString(4)),
                reader.GetString(5)),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<SessionAiEdit>>> ListAiEditsAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        return SqliteStatements.ReadAsync(
            connections,
            SelectSessionAiEdits,
            [("$session_id", sessionId)],
            reader => new SessionAiEdit(SqliteAiEditStore.Map(reader), reader.GetStringOrNull(10), reader.GetInt64(11) != 0),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<bool>> MarkJudgedAsync(long eventId, DateTimeOffset judgedAt, CancellationToken cancellationToken) =>
        SqliteStatements.WriteOneAsync(
            connections, MarkJudged, [("$id", eventId), ("$at", StoredTime.ToText(judgedAt))], cancellationToken);

    private static Event Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        reader.GetInt64(2),
        reader.GetInt32(3),
        StoredTime.FromText(reader.GetString(4)),
        ColumnValues.EventKind.FromText(reader.GetString(5)),
        reader.GetStringOrNull(6),
        reader.GetString(7));
}
