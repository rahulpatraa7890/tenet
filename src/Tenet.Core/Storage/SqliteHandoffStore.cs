using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The <c>handoffs</c> table behind <see cref="IHandoffStore"/>, and the reads of <see cref="IHandoffSourceStore"/>
/// over the capture and correction tables (SPEC.md §7.10; DECISIONS P5-3 f, g; R-PAT-4). Stored times are UTC "O" text,
/// so text order is time order.
/// </summary>
public sealed class SqliteHandoffStore : IHandoffStore, IHandoffSourceStore
{
    // One row per session: a second save replaces the first and keeps its id (DECISIONS P5-3 g).
    private const string Save =
        """
        INSERT INTO handoffs (session_id, task, done_json, next_step, half_done_json, rejected_json, updated_at)
        VALUES ($session_id, $task, $done_json, $next_step, $half_done_json, $rejected_json, $updated_at)
        ON CONFLICT (session_id) DO UPDATE SET
            task = excluded.task, done_json = excluded.done_json, next_step = excluded.next_step,
            half_done_json = excluded.half_done_json, rejected_json = excluded.rejected_json, updated_at = excluded.updated_at;
        """;

    // The 7-day window with each session's tool word and model in one query (T5.4 review): the updated_at index gives the
    // order (its entries end with the row id), and each session is found by its key. The limit keeps the read bounded.
    internal const string SelectUpdatedSince =
        """
        SELECT h.id, h.session_id, h.task, h.done_json, h.next_step, h.half_done_json, h.rejected_json, h.updated_at,
               s.tool, s.model
        FROM handoffs AS h JOIN sessions AS s ON s.id = h.session_id
        WHERE h.updated_at >= $since ORDER BY h.updated_at DESC, h.id DESC LIMIT $limit;
        """;

    // A payload that is not JSON, or has no string text, reads as NULL (no data).
    private const string SelectNewestUserMessage =
        """
        SELECT CASE WHEN json_valid(payload_json) AND json_type(payload_json, '$.text') = 'text'
                    THEN json_extract(payload_json, '$.text') END
        FROM events WHERE session_id = $session_id AND kind = 'user_msg'
        ORDER BY line_offset DESC, seq DESC LIMIT 1;
        """;

    // The tool's input is stored as a JSON string inside the payload (EventPayload.ToolCall); a payload that is not JSON
    // is not a call of that tool. instr() is a cheap, case-sensitive pre-filter: a payload without the tool's name is
    // skipped before any JSON function parses it (most tool calls of a session are not that tool). The exact match on
    // $.tool still decides. Chosen over a new index on events, which every hook's event insert would pay for. SQLite does
    // not promise the order in which AND terms run, so the JSON functions sit inside a CASE on json_valid.
    private const string SelectNewestToolInput =
        """
        SELECT CASE WHEN json_type(payload_json, '$.input') = 'text' THEN json_extract(payload_json, '$.input') END
        FROM events
        WHERE session_id = $session_id AND kind = 'tool_call' AND instr(payload_json, $tool) > 0
          AND CASE WHEN json_valid(payload_json)
                   THEN json_type(payload_json, '$.tool') = 'text' AND json_extract(payload_json, '$.tool') = $tool
                   ELSE 0 END
        ORDER BY line_offset DESC, seq DESC LIMIT 1;
        """;

    // The session's edited files first, then one pass over the commits for all of them at once, rather than one scan of
    // every commit per file. MATERIALIZED keeps SQLite from pushing the join's file into the commits pass, which would
    // run it once per file again. json_each compares the stored paths exactly (BINARY collation, an ordinal match;
    // DECISIONS P5-3 b).
    private const string SelectEditedFiles =
        """
        WITH edited AS (
            SELECT file, MAX(ts) AS edited_at FROM ai_edits WHERE session_id = $session_id GROUP BY file
        ),
        committed AS MATERIALIZED (
            SELECT f.value AS file, MAX(c.ts) AS committed_at
            FROM commits c, json_each(CASE WHEN json_valid(c.files_json) THEN c.files_json ELSE '[]' END) f
            WHERE f.type = 'text' AND f.value IN (SELECT file FROM edited)
            GROUP BY f.value
        )
        SELECT e.file, e.edited_at, m.committed_at
        FROM edited e LEFT JOIN committed m ON m.file = e.file;
        """;

    private const string SelectChatRuleStatements =
        """
        SELECT rule_statement FROM corrections
        WHERE session_id = $session_id AND source = 'chat' AND rule_statement IS NOT NULL
        ORDER BY ts, id;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteHandoffStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<Result> SaveAsync(HandoffState state, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (KeyFormat.CheckSessionId(state.SessionId) is { } invalid)
        {
            return Result.Failure(invalid);
        }

        var saved = await SqliteStatements.WriteOneAsync(
                connections,
                Save,
                [
                    ("$session_id", state.SessionId),
                    ("$task", state.Task?.Value),
                    ("$done_json", Json(state.Done)),
                    ("$next_step", state.NextStep?.Value),
                    ("$half_done_json", Json(state.HalfDoneFiles)),
                    ("$rejected_json", Json(state.RejectedApproaches)),
                    ("$updated_at", StoredTime.ToText(updatedAt)),
                ],
                cancellationToken)
            .ConfigureAwait(false);
        return saved.IsSuccess ? Result.Success() : Result.Failure(saved.Error);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<SessionHandoff>>> ListUpdatedSinceAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return SqliteStatements.ReadAsync(
            connections,
            SelectUpdatedSince,
            [("$since", StoredTime.ToText(since)), ("$limit", limit)],
            reader => new SessionHandoff(Map(reader), reader.GetString(8), reader.GetString(9)),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<string?>> GetNewestUserMessageAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        return ReadTextAsync(SelectNewestUserMessage, [("$session_id", sessionId)], cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<string?>> GetNewestToolInputAsync(string sessionId, string toolName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        ArgumentNullException.ThrowIfNull(toolName);
        return ReadTextAsync(SelectNewestToolInput, [("$session_id", sessionId), ("$tool", toolName)], cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<EditedFile>>> ListEditedFilesAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        return SqliteStatements.ReadAsync(
            connections,
            SelectEditedFiles,
            [("$session_id", sessionId)],
            reader => new EditedFile(
                reader.GetString(0),
                StoredTime.FromText(reader.GetString(1)),
                reader.GetStringOrNull(2) is { } committed ? StoredTime.FromText(committed) : null),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<string>>> ListChatRuleStatementsAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        return SqliteStatements.ReadAsync(
            connections, SelectChatRuleStatements, [("$session_id", sessionId)], reader => reader.GetString(0), cancellationToken);
    }

    // The single column of at most one row; null for no row or a NULL value.
    private async Task<Result<string?>> ReadTextAsync(
        string sql, IReadOnlyList<(string Name, object? Value)> parameters, CancellationToken cancellationToken)
    {
        var rows = await SqliteStatements.ReadAsync(connections, sql, parameters, reader => reader.GetStringOrNull(0), cancellationToken)
            .ConfigureAwait(false);
        return rows.IsSuccess ? Result<string?>.Success(rows.Value.SingleOrDefault()) : Result<string?>.Failure(rows.Error);
    }

    private static string Json(IReadOnlyList<Redacted<string>> values) =>
        JsonSerializer.Serialize([.. values.Select(value => value.Value)], StorageJsonContext.Default.StringArray);

    private static IReadOnlyList<string> Strings(string json) =>
        JsonSerializer.Deserialize(json, StorageJsonContext.Default.StringArray) ?? [];

    private static Domain.Handoff Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        reader.GetStringOrNull(2),
        Strings(reader.GetString(3)),
        reader.GetStringOrNull(4),
        Strings(reader.GetString(5)),
        Strings(reader.GetString(6)),
        StoredTime.FromText(reader.GetString(7)));
}
