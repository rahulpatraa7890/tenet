using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The <c>ai_edits</c> table behind <see cref="IAiEditStore"/>, <see cref="IAiEditMatchStore"/> and
/// <see cref="IAiEditAttributionStore"/> (R-PAT-4).
/// </summary>
public sealed class SqliteAiEditStore : IAiEditStore, IAiEditMatchStore, IAiEditAttributionStore
{
    // The unique key (session_id, line_offset, seq) makes a re-read line a no-op (SPEC.md §7.1 step 4). Also used by
    // SqliteCaptureBatchStore, so the ai_edits table is written by one statement.
    internal const string Insert =
        """
        INSERT INTO ai_edits (session_id, line_offset, seq, model, file, before_hash, after_text, ts, source)
        VALUES ($session_id, $line_offset, $seq, $model, $file, $before_hash, $after_text, $ts, $source)
        ON CONFLICT DO NOTHING
        RETURNING 1;
        """;

    private const string SelectBySession =
        """
        SELECT id, session_id, line_offset, seq, model, file, before_hash, after_text, ts, source
        FROM ai_edits WHERE session_id = $session_id ORDER BY id;
        """;

    // DECISIONS P2-2a: ai_edits keeps only before_hash, so the replaced text comes from the edit event's payload, joined
    // on the shared key. A missing replace_all (events stored before it was captured) reads as false (P2-2c). Times are
    // stored as fixed-width UTC "O" text, so they compare in order as text.
    private const string SelectUnmatched =
        """
        SELECT a.id, a.session_id, a.line_offset, a.seq, a.model, a.file, a.before_hash, a.after_text, a.ts, a.source,
               json_extract(e.payload_json, '$.replaced'),
               COALESCE(json_extract(e.payload_json, '$.replace_all'), 0)
        FROM ai_edits a
        JOIN events e ON e.session_id = a.session_id AND e.line_offset = a.line_offset AND e.seq = a.seq
        WHERE a.file = $file AND a.ts < $before AND a.matched_commit_sha IS NULL
          AND e.kind = 'edit' AND json_valid(e.payload_json)
        ORDER BY a.session_id, a.line_offset, a.seq;
        """;

    // SPEC.md §7.9 Details (DECISIONS W4-f T5.1-1): any session, live or history. "=" on TEXT is a binary (ordinal)
    // compare; times are fixed-width UTC "O" text, so they sort in time order, and the later stored wins a tie.
    private const string SelectNewestByFile =
        """
        SELECT id, session_id, line_offset, seq, model, file, before_hash, after_text, ts, source
        FROM ai_edits WHERE file = $file ORDER BY ts DESC, id DESC LIMIT $limit;
        """;

    private const string SelectWrittenBefore = "SELECT id, ts, after_text FROM ai_edits WHERE ts < $before ORDER BY id;";

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteAiEditStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> AddAsync(NewAiEdit aiEdit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aiEdit);
        if ((KeyFormat.CheckSessionId(aiEdit.SessionId) ?? KeyFormat.CheckHexDigest(aiEdit.BeforeHash, "before hash")) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(connections, Insert, Parameters(aiEdit), cancellationToken);
    }

    /// <summary>The parameters of <see cref="Insert"/> for <paramref name="aiEdit"/>.</summary>
    internal static (string Name, object? Value)[] Parameters(NewAiEdit aiEdit) =>
    [
        ("$session_id", aiEdit.SessionId),
        ("$line_offset", aiEdit.LineOffset),
        ("$seq", aiEdit.Seq),
        ("$model", aiEdit.Model.Value),
        ("$file", aiEdit.File.Value),
        ("$before_hash", aiEdit.BeforeHash),
        ("$after_text", aiEdit.AfterText.Value),
        ("$ts", StoredTime.ToText(aiEdit.Timestamp)),
        ("$source", ColumnValues.AiEditSource.ToText(aiEdit.Source)),
    ];

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<AiEdit>>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        return SqliteStatements.ReadAsync(
            connections, SelectBySession, [("$session_id", sessionId)], Map, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<UnmatchedAiEdit>>> ListUnmatchedAsync(
        string file, DateTimeOffset before, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);

        return SqliteStatements.ReadAsync(
            connections,
            SelectUnmatched,
            [("$file", file), ("$before", StoredTime.ToText(before))],
            reader => new UnmatchedAiEdit(Map(reader), reader.GetStringOrNull(10), reader.GetInt64(11) != 0),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<AiWrittenText>>> ListWrittenBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(
            connections,
            SelectWrittenBefore,
            [("$before", StoredTime.ToText(before))],
            reader => new AiWrittenText(reader.GetInt64(0), StoredTime.FromText(reader.GetString(1)), reader.GetString(2)),
            cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<AiEdit>>> ListNewestByFileAsync(string file, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        return SqliteStatements.ReadAsync(
            connections, SelectNewestByFile, [("$file", file), ("$limit", limit)], Map, cancellationToken);
    }

    /// <summary>Maps the first ten columns (id … source, in table order) of an <c>ai_edits</c> row.</summary>
    internal static AiEdit Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        reader.GetInt64(2),
        reader.GetInt32(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetStringOrNull(6),
        reader.GetString(7),
        StoredTime.FromText(reader.GetString(8)),
        ColumnValues.AiEditSource.FromText(reader.GetString(9)));
}
