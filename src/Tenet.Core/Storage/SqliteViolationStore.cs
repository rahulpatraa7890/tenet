using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>violations</c> table behind <see cref="IViolationStore"/> (R-PAT-4; ARCHITECTURE.md §5; DECISIONS W4-d).</summary>
public sealed class SqliteViolationStore : IViolationStore
{
    private const string Columns = "id, rule_id, mode, model, tool, source, session_id, file, line, content_hash, occurrence, ts, status, reason";

    // On the unique key violations_key only, the stored row is kept and only its line moves to the hit's latest
    // position (DECISIONS T4.3-1); a CHECK failure is still an error.
    private const string Insert =
        """
        INSERT INTO violations (rule_id, mode, model, tool, source, session_id, file, line, content_hash, occurrence, ts, status, reason)
        VALUES ($rule_id, $mode, $model, $tool, $source, $session_id, $file, $line, $content_hash, $occurrence, $ts, $status, $reason)
        ON CONFLICT (rule_id, file, coalesce(session_id, ''), source, content_hash, occurrence) DO UPDATE SET line = excluded.line;
        """;

    private const string SelectByKey =
        $"""
        SELECT {Columns} FROM violations
        WHERE rule_id = $rule_id AND file = $file AND coalesce(session_id, '') = coalesce($session_id, '')
          AND source = $source AND content_hash = $content_hash AND occurrence = $occurrence;
        """;

    private const string SelectById = $"SELECT {Columns} FROM violations WHERE id = $id;";

    private const string SelectOpen =
        $"""
        SELECT {Columns} FROM violations
        WHERE file = $file AND status = 'open' AND source = $source AND coalesce(session_id, '') = coalesce($session_id, '')
        ORDER BY id;
        """;

    private const string SelectMarked =
        $"""
        SELECT {Columns} FROM violations
        WHERE file = $file AND status IN ('wrong', 'not_wanted')
        ORDER BY id;
        """;

    private const string SelectStatus = "SELECT status FROM violations WHERE id = $id;";

    // A move back to open clears the reason, so an open row never has one (DECISIONS T4.3-8).
    private const string UpdateStatus =
        "UPDATE violations SET status = $status, reason = CASE WHEN $status = 'open' THEN NULL ELSE coalesce($reason, reason) END WHERE id = $id;";

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteViolationStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Violation>>> RecordAsync(IReadOnlyList<NewViolation> violations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(violations);
        foreach (var violation in violations)
        {
            CheckArguments(violation);
        }

        if (violations.Select(Refusal).OfType<Error>().FirstOrDefault() is { } refused)
        {
            return Task.FromResult(Result<IReadOnlyList<Violation>>.Failure(refused));
        }

        return SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                var stored = new List<Violation>(violations.Count);
                foreach (var violation in violations)
                {
                    await SqliteStatements.ExecuteAsync(transaction, Insert, Parameters(violation), cancellationToken).ConfigureAwait(false);
                    stored.Add((await SqliteStatements.ReadFirstAsync(transaction, SelectByKey, Parameters(violation), Map, cancellationToken)
                        .ConfigureAwait(false))!);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<IReadOnlyList<Violation>>.Success(stored);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Violation?>> GetAsync(long id, CancellationToken cancellationToken) =>
        SqliteStatements.ReadSingleAsync(connections, SelectById, [("$id", id)], Map, cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Violation>>> ListOpenAsync(
        Redacted<string> file, ViolationSource source, string? sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (sessionId is not null && KeyFormat.CheckSessionId(sessionId) is { } invalid)
        {
            return Task.FromResult(Result<IReadOnlyList<Violation>>.Failure(invalid));
        }

        return SqliteStatements.ReadAsync(
            connections,
            SelectOpen,
            [("$file", file.Value), ("$source", ColumnValues.ViolationSource.ToText(source)), ("$session_id", sessionId)],
            Map,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Violation>>> ListMarkedAsync(Redacted<string> file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        return SqliteStatements.ReadAsync(connections, SelectMarked, [("$file", file.Value)], Map, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<bool>> TransitionAsync(
        IReadOnlyList<long> ids, ViolationStatus to, Redacted<string>? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        CheckReason(to, reason);
        if (ids.Count == 0)
        {
            return Task.FromResult(Result<bool>.Success(true));
        }

        return SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                foreach (var id in ids.Distinct())
                {
                    if (await SqliteStatements.ScalarAsync(transaction, SelectStatus, [("$id", id)], cancellationToken).ConfigureAwait(false)
                        is not string status)
                    {
                        return Result<bool>.Success(false);
                    }

                    var moved = ViolationLifecycle.Transition(ColumnValues.ViolationStatus.FromText(status), to);
                    if (!moved.IsSuccess)
                    {
                        return Result<bool>.Failure(moved.Error);
                    }

                    await SqliteStatements.ExecuteAsync(
                        transaction,
                        UpdateStatus,
                        [("$status", ColumnValues.ViolationStatus.ToText(moved.Value)), ("$reason", reason?.Value), ("$id", id)],
                        cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<bool>.Success(true);
            },
            cancellationToken);
    }

    // A wrong mode, line, occurrence or reason is the caller's bug, not an expected failure (R-PAT-9).
    private static void CheckArguments(NewViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        ArgumentNullException.ThrowIfNull(violation.Model);
        ArgumentNullException.ThrowIfNull(violation.File);
        if (violation.Mode == RuleMode.Off)
        {
            throw new ArgumentException("A rule in off mode is not run, so it records no violation (SPEC.md §4.1).", nameof(violation));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(violation.Line, 1, nameof(violation));
        ArgumentOutOfRangeException.ThrowIfNegative(violation.Occurrence, nameof(violation));
        CheckReason(violation.Status, violation.Reason);
    }

    // Only a suppression or a bypass carries a reason (SPEC.md §7.8 step 3, §7.16).
    private static void CheckReason(ViolationStatus status, Redacted<string>? reason)
    {
        if ((status is ViolationStatus.Suppressed or ViolationStatus.Bypassed) != (reason is not null))
        {
            throw new ArgumentException(
                "A suppressed or bypassed violation needs its reason, and no other status takes one.", nameof(reason));
        }
    }

    // The plain keys are checked by format and never echoed (SPEC.md §6, R-ERR-5).
    private static Error? Refusal(NewViolation violation) =>
        KeyFormat.CheckSlug(violation.RuleId, "rule id")
        ?? (violation.SessionId is null ? null : KeyFormat.CheckSessionId(violation.SessionId))
        ?? KeyFormat.CheckSha256(violation.ContentHash, "content hash")
        ?? (ViolationLifecycle.Start(violation.Status) is { IsSuccess: false } start ? start.Error : null);

    private static (string Name, object? Value)[] Parameters(NewViolation violation) =>
    [
        ("$rule_id", violation.RuleId),
        ("$mode", ColumnValues.RuleMode.ToText(violation.Mode)),
        ("$model", violation.Model.Value),
        ("$tool", violation.Tool is { } tool ? ColumnValues.AiTool.ToText(tool) : null),
        ("$source", ColumnValues.ViolationSource.ToText(violation.Source)),
        ("$session_id", violation.SessionId),
        ("$file", violation.File.Value),
        ("$line", violation.Line),
        ("$content_hash", violation.ContentHash),
        ("$occurrence", violation.Occurrence),
        ("$ts", StoredTime.ToText(violation.Timestamp)),
        ("$status", ColumnValues.ViolationStatus.ToText(violation.Status)),
        ("$reason", violation.Reason?.Value),
    ];

    private static Violation Map(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        ColumnValues.RuleMode.FromText(reader.GetString(2)),
        reader.GetString(3),
        reader.GetStringOrNull(4) is { } tool ? ColumnValues.AiTool.FromText(tool) : null,
        ColumnValues.ViolationSource.FromText(reader.GetString(5)),
        reader.GetStringOrNull(6),
        reader.GetString(7),
        reader.GetInt32(8),
        reader.GetString(9),
        reader.GetInt32(10),
        StoredTime.FromText(reader.GetString(11)),
        ColumnValues.ViolationStatus.FromText(reader.GetString(12)),
        reader.GetStringOrNull(13));
}
