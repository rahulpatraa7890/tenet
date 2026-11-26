using Microsoft.Data.Sqlite;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Saves an ingest batch into <c>events</c>, <c>ai_edits</c> and <c>sessions.read_offset</c> in one transaction behind
/// <see cref="ICaptureBatchStore"/> (R-PAT-4; SPEC.md §6, §7.1 steps 6 and 7).
/// </summary>
public sealed class SqliteCaptureBatchStore : ICaptureBatchStore
{
    // Compare-and-set: the offset moves only from the value the batch was read from. When two hooks of one session
    // read the same lines, the second finds the offset moved, changes no row, and its whole batch is rolled back.
    private const string AdvanceReadOffset =
        """
        UPDATE sessions SET read_offset = $next_read_offset
        WHERE id = $id AND read_offset = $read_offset;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteCaptureBatchStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> SaveAsync(CaptureBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentOutOfRangeException.ThrowIfNegative(batch.ReadOffset);
        ArgumentOutOfRangeException.ThrowIfNegative(batch.NextReadOffset);
        if (CheckKeys(batch) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.InTransactionAsync(connections, transaction => SaveAsync(transaction, batch, cancellationToken), cancellationToken);
    }

    private static Error? CheckKeys(CaptureBatch batch)
    {
        if (KeyFormat.CheckSessionId(batch.SessionId) is { } invalid)
        {
            return invalid;
        }

        if (batch.Events.Any(e => e.SessionId != batch.SessionId) || batch.AiEdits.Any(e => e.SessionId != batch.SessionId))
        {
            throw new ArgumentException("Every record of a capture batch belongs to the batch's session.", nameof(batch));
        }

        return batch.AiEdits.Select(edit => KeyFormat.CheckHexDigest(edit.BeforeHash, "before hash")).FirstOrDefault(error => error is not null);
    }

    private static async Task<Result<bool>> SaveAsync(SqliteTransaction transaction, CaptureBatch batch, CancellationToken cancellationToken)
    {
        var advanced = await SqliteStatements.ExecuteAsync(
            transaction,
            AdvanceReadOffset,
            [("$id", batch.SessionId), ("$read_offset", batch.ReadOffset), ("$next_read_offset", batch.NextReadOffset)],
            cancellationToken).ConfigureAwait(false);
        if (advanced == 0)
        {
            return Result<bool>.Success(false);
        }

        foreach (var newEvent in batch.Events)
        {
            await SqliteStatements.ExecuteAsync(
                transaction, SqliteEventStore.Insert, SqliteEventStore.Parameters(newEvent), cancellationToken).ConfigureAwait(false);
        }

        foreach (var aiEdit in batch.AiEdits)
        {
            await SqliteStatements.ExecuteAsync(
                transaction, SqliteAiEditStore.Insert, SqliteAiEditStore.Parameters(aiEdit), cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<bool>.Success(true);
    }
}
