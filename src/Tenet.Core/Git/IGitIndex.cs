using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// Questions about git's index (SPEC.md §5.7, §6), split from <see cref="IGitClient"/> to keep each interface small
/// (R-SOLID-I). Asked through the same hardened command line (R-SEC-10); <c>ls-files</c> triggers no git hook.
/// </summary>
public interface IGitIndex
{
    /// <summary>
    /// Every index entry at or below any of the repository-relative <paramref name="paths"/>, matched literally (never as a
    /// pattern) in any upper or lower case, spelled as git has it; a gitlink (a submodule) is marked. One git
    /// <c>ls-files</c> call answers all the paths; none is made when there are no paths. Fails with GitFailed.
    /// </summary>
    Task<Result<IReadOnlyList<GitIndexEntry>>> EntriesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken);
}
