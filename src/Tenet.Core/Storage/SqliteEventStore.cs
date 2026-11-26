using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>events</c> table behind <see cref="IEventStore"/> (R-PAT-4).</summary>
public sealed class SqliteEventStore : IEventStore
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
