using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Core.Repository;

/// <summary>
/// Refuses files in <c>.tenet/</c> that the repository itself may have supplied (SPEC.md §5.7, R-SEC-9): a file git
/// tracks, and every file when <c>.tenet</c> is a submodule or nested repository (a gitlink in the index, or a
/// <c>.tenet/.git</c> folder or file), because git does not list the files inside a submodule. Every caller of the
/// git-tracked check uses this one guard (session-start, post-commit, sync; later doctor and uninstall).
/// </summary>
public sealed class CommittedFileGuard
{
    private readonly IGitClient git;
    private readonly string repoRoot;

    /// <summary>Creates the guard for the repository at <paramref name="repoRoot"/>, asking git through <paramref name="git"/>.</summary>
    public CommittedFileGuard(IGitClient git, string repoRoot)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        this.git = git;
        this.repoRoot = repoRoot;
    }

    /// <summary>
    /// Success when <c>.tenet</c> is neither a submodule nor a nested repository and git tracks none of
    /// <paramref name="files"/> (repository-relative, forward slashes) that exist on disk. Fails with ConfigInvalid
    /// naming the reason, or with the git error when git could not be asked.
    /// </summary>
    public async Task<Result> CheckAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);

        // A checked-out submodule or a nested repository shows on disk, so it is refused without starting git.
        var nested = Path.Combine(repoRoot, TenetFolder.Name, ".git");
        if (Directory.Exists(nested) || File.Exists(nested))
        {
            return Result.Failure(InSubmodule());
        }

        var gitlink = await git.IsGitlinkAsync(TenetFolder.Name, cancellationToken).ConfigureAwait(false);
        if (!gitlink.IsSuccess)
        {
            return Result.Failure(gitlink.Error);
        }

        if (gitlink.Value)
        {
            return Result.Failure(InSubmodule());
        }

        // Only a file on disk can be opened, so only those are asked about: one git ls-files each.
        foreach (var file in files.Where(file => File.Exists(Path.Combine(repoRoot, file))))
        {
            var tracked = await git.IsTrackedAsync(file, cancellationToken).ConfigureAwait(false);
            if (!tracked.IsSuccess)
            {
                return Result.Failure(tracked.Error);
            }

            if (tracked.Value)
            {
                return Result.Failure(new Error(
                    ErrorCode.ConfigInvalid,
                    $"{file} is tracked by git. A repository is untrusted, so Tenet does not use a file it committed; remove it from git (git rm --cached {file}) and run Tenet again."));
            }
        }

        return Result.Success();
    }

    private static Error InSubmodule() => new(
        ErrorCode.ConfigInvalid,
        $"{TenetFolder.Name} is a git submodule or nested repository, so its files may come from someone else's commit. A repository is untrusted, so Tenet does not use them; make {TenetFolder.Name} a plain folder of this repository (tenet init) and run Tenet again.");
}
