using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// The untracked files of the working tree (DECISIONS W4-d T4.5 (3)), split from <see cref="IGitIndex"/> to keep each
/// interface small (R-SOLID-I). Asked through the same hardened command line (R-SEC-10); <c>ls-files</c> triggers no git hook.
/// </summary>
public interface IGitUntrackedFiles
{
    /// <summary>
    /// Every untracked file that git does not ignore (<c>ls-files -z --others --exclude-standard</c>), repository-relative
    /// with forward slashes, spelled as git has it; a nested repository is left out. At most 1 MiB of output; over it is
    /// ProcessOutputTooLarge.
    /// </summary>
    Task<Result<IReadOnlyList<string>>> UntrackedAsync(CancellationToken cancellationToken);
}
