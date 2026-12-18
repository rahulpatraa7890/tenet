using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// The questions of <c>tenet check</c> to git (SPEC.md §7.8, Details of <c>tenet check</c>; DECISIONS W4-d T4.5 (1), (8),
/// W4-f T4.5-1), split from <see cref="IGitClient"/> to keep each interface small (R-SOLID-I). Asked through the same
/// hardened command line (R-SEC-10); none of these calls triggers a git hook. Revisions come from Tenet, never from the
/// repository, and are passed after <c>--end-of-options</c>.
/// </summary>
public interface IGitChanges
{
    /// <summary>
    /// The output limit of the check's diffs, 16 MiB (DECISIONS W4-d T4.3 (5), T4.3-10): the diffs of this interface use
    /// it, and callers of <see cref="IGitClient.DiffAsync"/> and <see cref="IGitClient.StagedDiffAsync"/> pass it.
    /// </summary>
    const int MaxDiffBytes = GitOutputLimits.Diff;

    /// <summary>The changed lines of the working tree against the index (the changes not staged); over 16 MiB is ProcessOutputTooLarge.</summary>
    Task<Result<IReadOnlyList<DiffHunk>>> UnstagedDiffAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The changed lines of <paramref name="commit"/> against <paramref name="parent"/>, or against the empty tree when it
    /// is null (a root commit is wholly changed); over 16 MiB is ProcessOutputTooLarge.
    /// </summary>
    Task<Result<IReadOnlyList<DiffHunk>>> CommitDiffAsync(string? parent, string commit, CancellationToken cancellationToken);

    /// <summary>True when <paramref name="revision"/> names a commit (<c>rev-parse --verify</c>); false when it names nothing.</summary>
    Task<Result<bool>> CommitExistsAsync(string revision, CancellationToken cancellationToken);

    /// <summary>True when the repository is a shallow clone (<c>rev-parse --is-shallow-repository</c>).</summary>
    Task<Result<bool>> IsShallowAsync(CancellationToken cancellationToken);

    /// <summary>The text of the staged (stage 0) version of the repository-relative <paramref name="path"/>, at most 1 MiB (the snippet limit; DECISIONS T4.5-a9); more is <see cref="ErrorCode.ProcessOutputTooLarge"/>.</summary>
    Task<Result<string>> ShowStagedFileAsync(string path, CancellationToken cancellationToken);
}
