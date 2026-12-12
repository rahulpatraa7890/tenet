using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// The index listing of a backtest, read in pages (SPEC.md §7.6, §7.13; DECISIONS P3-6 (t)): split from
/// <see cref="IGitIndex"/>, whose callers keep its fixed 1 MiB limit (R-SOLID-I).
/// </summary>
public interface IGitIndexListing
{
    /// <summary>
    /// Every index entry at or below any of the repository-relative <paramref name="paths"/>, matched literally in any
    /// upper or lower case, as <see cref="IGitIndex.EntriesAsync"/> gives them, in one git call whose output may hold at
    /// most <paramref name="maxOutputBytes"/>: more is <see cref="ErrorCode.ProcessOutputTooLarge"/>.
    /// </summary>
    Task<Result<IReadOnlyList<GitIndexEntry>>> ListAsync(IReadOnlyList<string> paths, int maxOutputBytes, CancellationToken cancellationToken);
}
