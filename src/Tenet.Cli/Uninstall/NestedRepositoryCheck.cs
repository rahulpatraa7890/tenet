using Tenet.Core.Git;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// Whether one of Tenet's folders (<c>.tenet</c>, <c>.tenet/logs</c>) is a submodule or nested repository: a gitlink in
/// git's index or a <c>.git</c> in it. Its files then come from someone else's repository, and git here does not count
/// them as tracked (T1.17 security review), so <c>tenet uninstall</c> neither trusts nor deletes them (SPEC.md §7.15).
/// When git cannot answer, the folder is not trusted either (fail closed).
/// </summary>
internal sealed class NestedRepositoryCheck(IGitClient git)
{
    /// <summary>
    /// Null when <paramref name="folder"/> (repository-relative, with <c>/</c>) is a plain folder of this repository;
    /// otherwise the reason it is not, as the start of a sentence.
    /// </summary>
    public async Task<string?> ReasonAsync(string repositoryRoot, string folder, CancellationToken cancellationToken)
    {
        var gitlink = await git.IsGitlinkAsync(folder, cancellationToken).ConfigureAwait(false);
        var nested = Path.Combine(repositoryRoot, folder, ".git");
        if (gitlink.IsSuccess && !gitlink.Value && !Directory.Exists(nested) && !File.Exists(nested))
        {
            return null;
        }

        return $"{folder} is a submodule or nested repository"
               + (gitlink.IsSuccess ? "" : $" or could not be checked ({gitlink.Error.Message})");
    }
}
