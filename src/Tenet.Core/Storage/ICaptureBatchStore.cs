using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Saves one ingest batch in a single short <c>BEGIN IMMEDIATE</c> transaction, so a transcript line is never stored
/// twice (SPEC.md §6, §7.1 steps 6 and 7; R-PAT-4).
/// </summary>
public interface ICaptureBatchStore
{
    /// <summary>
    /// Stores the batch's events and AI edits and moves the session's read offset to <c>NextReadOffset</c>, all or
    /// nothing. True when saved; false, with nothing written, when the session is not stored or its read offset is no
    /// longer <c>ReadOffset</c> (another ingest saved those lines first). An event or AI edit already stored with the same
    /// session, line offset and seq is skipped. Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> SaveAsync(CaptureBatch batch, CancellationToken cancellationToken);
}
