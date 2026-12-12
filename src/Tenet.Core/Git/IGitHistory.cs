using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// The backtest's questions to git (SPEC.md §6, §7.6; DECISIONS P3-6), split from <see cref="IGitClient"/> to keep each
/// interface small (R-SOLID-I). Asked through the same hardened command line (R-SEC-10); neither call triggers a git hook.
/// </summary>
public interface IGitHistory
{
    /// <summary>
    /// One page of the first-parent history from <c>HEAD</c>, newest first: <paramref name="maxCount"/> commits after the
    /// first <paramref name="skip"/>, each with its first parent and the files it changed against that parent (every file
    /// of a root commit), with no patches, and the size of git's output. The listing may hold at most <paramref name="maxOutputBytes"/>; over it is
    /// <see cref="ErrorCode.ProcessOutputTooLarge"/>.
    /// </summary>
    Task<Result<HistoryPage>> FirstParentHistoryAsync(int skip, int maxCount, int maxOutputBytes, CancellationToken cancellationToken);

    /// <summary>
    /// The changed line ranges (<c>-U0</c>, no renames) of <paramref name="commit"/> against <paramref name="firstParent"/>, or
    /// against the empty tree when it is null, for the repo-relative <paramref name="paths"/> only, taken literally. The
    /// diffs together may hold at most <paramref name="maxOutputBytes"/>; over it is
    /// <see cref="ErrorCode.ProcessOutputTooLarge"/>. No paths asks git nothing.
    /// </summary>
    Task<Result<IReadOnlyList<FileLineChanges>>> CommitChangesAsync(
        string commit, string? firstParent, IReadOnlyList<string> paths, int maxOutputBytes, CancellationToken cancellationToken);
}
