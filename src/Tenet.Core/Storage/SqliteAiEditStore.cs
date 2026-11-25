using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>The <c>ai_edits</c> table behind <see cref="IAiEditStore"/> (R-PAT-4).</summary>
public sealed class SqliteAiEditStore : IAiEditStore
{
    private const string Insert =
        """
        INSERT INTO ai_edits (session_id, model, file, before_hash, after_text, ts, source)
        VALUES ($session_id, $model, $file, $before_hash, $after_text, $ts, $source)
        RETURNING id;
        """;

    private const string SelectBySession =
        """
        SELECT id, session_id, model, file, before_hash, after_text, ts, source
        FROM ai_edits WHERE session_id = $session_id ORDER BY id;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteAiEditStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<long> AddAsync(NewAiEdit aiEdit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aiEdit);

        var id = await SqliteStatements.WriteAsync(
            connections,
            Insert,
            [
                ("$session_id", aiEdit.SessionId.Value),
                ("$model", aiEdit.Model.Value),
                ("$file", aiEdit.File.Value),
                ("$before_hash", aiEdit.BeforeHash?.Value),
                ("$after_text", aiEdit.AfterText.Value),
                ("$ts", StoredTime.ToText(aiEdit.Timestamp)),
                ("$source", ColumnValues.AiEditSource.ToText(aiEdit.Source)),
            ],
            cancellationToken).ConfigureAwait(false);

        return (long)id!;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AiEdit>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        return SqliteStatements.ReadAsync(
            connections, SelectBySession, [("$session_id", sessionId)], Map, cancellationToken);
    }

    private static AiEdit Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetStringOrNull(4),
        reader.GetString(5),
        StoredTime.FromText(reader.GetString(6)),
        ColumnValues.AiEditSource.FromText(reader.GetString(7)));
}
