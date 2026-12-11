using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Which commits silent corrections have processed (SPEC.md §7.2 "Bookkeeping", "Matching"; R-PAT-4).</summary>
public interface ICommitScanStore
{
    /// <summary>
    /// The commits not yet processed for silent corrections (<c>corrections_scanned_at</c> is NULL), oldest first;
    /// fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<Commit>>> ListUnscannedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// True when a commit other than <paramref name="exceptSha"/> with patch id <paramref name="patchId"/> has already
    /// been processed (SPEC.md §7.2 <c>DuplicatePatchFilter</c>; DECISIONS P2-3); fails with DatabaseBusy.
    /// </summary>
    Task<Result<bool>> IsPatchScannedAsync(string patchId, string exceptSha, CancellationToken cancellationToken);

    /// <summary>
    /// Marks commit <paramref name="sha"/> processed at <paramref name="scannedAt"/> and, in the same transaction, matches
    /// to it each AI edit of <paramref name="matchedAiEditIds"/> that is not yet matched to a commit (DECISIONS P2-29);
    /// true when the commit was found. Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> MarkScannedAsync(
        string sha, DateTimeOffset scannedAt, IReadOnlyList<long> matchedAiEditIds, CancellationToken cancellationToken);
}
