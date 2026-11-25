using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>The <c>events</c> table behind <see cref="IEventStore"/> (R-PAT-4).</summary>
public sealed class SqliteEventStore : IEventStore
{
    private const string Insert =
        """
        INSERT INTO events (session_id, ts, kind, file, payload_json)
        VALUES ($session_id, $ts, $kind, $file, $payload_json)
        RETURNING id;
        """;

    private const string SelectBySession =
        """
        SELECT id, session_id, ts, kind, file, payload_json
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
    public async Task<long> AddAsync(NewEvent newEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(newEvent);

        var id = await SqliteStatements.WriteAsync(
            connections,
            Insert,
            [
                ("$session_id", newEvent.SessionId.Value),
                ("$ts", StoredTime.ToText(newEvent.Timestamp)),
                ("$kind", ColumnValues.EventKind.ToText(newEvent.Kind)),
                ("$file", newEvent.File?.Value),
                ("$payload_json", newEvent.PayloadJson.Value),
            ],
            cancellationToken).ConfigureAwait(false);

        return (long)id!;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Event>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        return SqliteStatements.ReadAsync(
            connections, SelectBySession, [("$session_id", sessionId)], Map, cancellationToken);
    }

    private static Event Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        StoredTime.FromText(reader.GetString(2)),
        ColumnValues.EventKind.FromText(reader.GetString(3)),
        reader.GetStringOrNull(4),
        reader.GetString(5));
}
