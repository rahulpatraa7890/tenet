using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Core.Repository;

/// <summary>
/// Refuses files in <c>.tenet/</c> that the repository itself may have supplied (SPEC.md §5.7, R-SEC-9): a file git
/// tracks, and every file when <c>.tenet</c> is a submodule or nested repository (a gitlink in the index, or a
/// <c>.tenet/.git</c> folder or file), because git does not list the files inside a submodule. On Windows the 8.3 short
/// names of <c>.tenet</c> and of each file count too, because git can write a committed <c>TENET~1/tenet.db</c> through
/// the alias. Every caller of the git-tracked check uses this one guard (session-start, post-commit, sync; later doctor
/// and uninstall).
/// </summary>
public sealed class CommittedFileGuard
{
    private readonly IGitIndex index;
    private readonly IShortNames shortNames;
    private readonly string repoRoot;

    /// <summary>
    /// Creates the guard for the repository at <paramref name="repoRoot"/>, asking git's index through
    /// <paramref name="index"/> and the file system for short names through <paramref name="shortNames"/>.
    /// </summary>
    public CommittedFileGuard(IGitIndex index, IShortNames shortNames, string repoRoot)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(shortNames);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        this.index = index;
        this.shortNames = shortNames;
        this.repoRoot = repoRoot;
    }

    /// <summary>
    /// Success when <c>.tenet</c> is neither a submodule nor a nested repository and git tracks none of
    /// <paramref name="files"/> (repository-relative under <c>.tenet/</c>, forward slashes) that exist on disk, under any
    /// spelling. One git call answers it all. Fails with ConfigInvalid naming the reason (and the path as git has it), or
    /// with the git error when git could not be asked.
    /// </summary>
    public async Task<Result> CheckAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);

        // A checked-out submodule or a nested repository shows on disk, so it is refused without starting git.
        var folder = Path.Combine(repoRoot, TenetFolder.Name);
        var nested = Path.Combine(folder, ".git");
        if (Directory.Exists(nested) || File.Exists(nested))
        {
            return Result.Failure(InSubmodule());
        }

        string[] folderSpellings = [TenetFolder.Name, .. Short(folder)];

        // Only a file on disk can be opened, so only those are asked about.
        var fileSpellings = files
            .Where(file => File.Exists(Path.Combine(repoRoot, file)))
            .SelectMany(file => Spellings(folderSpellings, file))
            .ToArray();

        var entries = await index.EntriesAsync([.. folderSpellings, .. fileSpellings], cancellationToken).ConfigureAwait(false);
        if (!entries.IsSuccess)
        {
            return Result.Failure(entries.Error);
        }

        if (entries.Value.Any(entry => entry.IsGitlink && folderSpellings.Contains(entry.Path, StringComparer.OrdinalIgnoreCase)))
        {
            return Result.Failure(InSubmodule());
        }

        return entries.Value.FirstOrDefault(entry => !entry.IsGitlink && fileSpellings.Contains(entry.Path, StringComparer.OrdinalIgnoreCase))
            is { } tracked
            ? Result.Failure(new Error(
                ErrorCode.ConfigInvalid,
                $"{tracked.Path} is tracked by git. A repository is untrusted, so Tenet does not use a file it committed; remove it from git (git rm --cached -- {tracked.Path}) and run Tenet again."))
            : Result.Success();
    }

    private static Error InSubmodule() => new(
        ErrorCode.ConfigInvalid,
        $"{TenetFolder.Name} is a git submodule or nested repository, so its files may come from someone else's commit. A repository is untrusted, so Tenet does not use them; make {TenetFolder.Name} a plain folder of this repository (tenet init) and run Tenet again.");

    // The file under each spelling of the folder, by its name and by its short name.
    private IEnumerable<string> Spellings(string[] folderSpellings, string file)
    {
        var name = Path.GetFileName(file);
        string[] names = [name, .. Short(Path.Combine(repoRoot, file))];
        return folderSpellings.SelectMany(folder => names.Select(fileName => $"{folder}/{fileName}"));
    }

    private string[] Short(string fullPath) => shortNames.Of(fullPath) is { } shortName ? [shortName] : [];
}
