using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Core.Repository;

/// <summary>
/// Refuses files in <c>.tenet/</c> that the repository itself may have supplied (SPEC.md §5.7, §7.15, R-SEC-9): a file git
/// tracks, and every file when <c>.tenet</c> (or a folder below it that holds an asked file, such as <c>.tenet/logs</c>)
/// is a submodule or nested repository (a gitlink in the index, or a <c>.git</c> folder or file in it), because git does
/// not list the files inside a submodule. On Windows the 8.3 short names of <c>.tenet</c>, of each folder below it and of
/// each file count too, because git can write a committed <c>TENET~1/tenet.db</c> through the alias. Every caller of the
/// git-tracked check uses this one guard (session-start, post-commit, sync, doctor, uninstall).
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
    /// Success when <see cref="TrackedAsync"/> finds no tracked file. Fails with ConfigInvalid naming the first tracked
    /// file as git has it, or with the failure of <see cref="TrackedAsync"/>.
    /// </summary>
    public async Task<Result> CheckAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        var tracked = await TrackedAsync(files, cancellationToken).ConfigureAwait(false);
        if (!tracked.IsSuccess)
        {
            return Result.Failure(tracked.Error);
        }

        return tracked.Value is [var first, ..]
            ? Result.Failure(new Error(
                ErrorCode.ConfigInvalid,
                $"{first.IndexPath} is tracked by git. A repository is untrusted, so Tenet does not use a file it committed; remove it from git (git rm --cached -- {first.IndexPath}) and run Tenet again."))
            : Result.Success();
    }

    /// <summary>
    /// The files among <paramref name="files"/> (repository-relative below <c>.tenet/</c>, forward slashes) that exist on
    /// disk and that git tracks under any spelling, in the order of <paramref name="files"/>, each with the path git has
    /// for it. One git call answers it all. Fails with ConfigInvalid when <c>.tenet</c>, or a folder below it holding one
    /// of those files, is a submodule or nested repository, or when a short name cannot be read (fail closed); fails with
    /// the git error when git could not be asked.
    /// </summary>
    public Task<Result<IReadOnlyList<TrackedFile>>> TrackedAsync(IReadOnlyList<string> files, CancellationToken cancellationToken) =>
        TrackedAsync(files, [], cancellationToken);

    /// <summary>
    /// As <see cref="TrackedAsync(IReadOnlyList{string}, CancellationToken)"/>, and also fails when one of
    /// <paramref name="folders"/> (below <c>.tenet/</c>, forward slashes) is a submodule or nested repository, even
    /// when it holds none of the files: <c>tenet uninstall --purge</c> then purges nothing (SPEC.md §7.15, owner
    /// decision 2026-12-08).
    /// </summary>
    public async Task<Result<IReadOnlyList<TrackedFile>>> TrackedAsync(
        IReadOnlyList<string> files, IReadOnlyList<string> folders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(folders);
        ThrowIfOutsideTenet(files, nameof(files));
        ThrowIfOutsideTenet(folders, nameof(folders));

        // Only a file on disk can be opened, so only those are asked about. .tenet and the named folders are always asked
        // about; another folder below .tenet only when it holds such a file (a submodule deeper inside .tenet does not
        // hold the database, §5.7).
        var onDisk = files.Where(file => File.Exists(Path.Combine(repoRoot, file))).ToList();
        var asked = new SortedSet<string>(StringComparer.Ordinal) { TenetFolder.Name };
        foreach (var path in onDisk.Concat(folders.Select(folder => folder + "/")))
        {
            for (var slash = path.IndexOf('/', TenetFolder.Name.Length + 1); slash >= 0; slash = path.IndexOf('/', slash + 1))
            {
                asked.Add(path[..slash]);
            }
        }

        return await AskAsync(onDisk, asked, cancellationToken).ConfigureAwait(false);
    }

    // One git call for every spelling of `onDisk` and `folders`; see TrackedAsync.
    private async Task<Result<IReadOnlyList<TrackedFile>>> AskAsync(
        List<string> onDisk, SortedSet<string> folders, CancellationToken cancellationToken)
    {
        // A checked-out submodule or a nested repository shows on disk, so it is refused without starting git.
        if (folders.FirstOrDefault(folder => HasGit(Path.Combine(repoRoot, folder))) is { } nested)
        {
            return Refused(InSubmodule(nested));
        }

        // Every spelling of each path: each part by its name and by its short name. A short name that cannot be read
        // fails the check (fail closed).
        var spellings = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var path in folders.Concat(onDisk))
        {
            var spelled = Spellings(path, spellings);
            if (!spelled.IsSuccess)
            {
                return Refused(new Error(ErrorCode.ConfigInvalid, spelled.Error.Message));
            }
        }

        var entries = await index.EntriesAsync(
            [.. folders.Concat(onDisk).SelectMany(path => spellings[path]).Distinct(StringComparer.Ordinal)],
            cancellationToken).ConfigureAwait(false);
        if (!entries.IsSuccess)
        {
            return Result<IReadOnlyList<TrackedFile>>.Failure(entries.Error);
        }

        var gitlinks = entries.Value.Where(entry => entry.IsGitlink).ToList();
        if (folders.FirstOrDefault(folder => gitlinks.Any(entry => spellings[folder].Contains(entry.Path, StringComparer.OrdinalIgnoreCase)))
            is { } submodule)
        {
            return Refused(InSubmodule(submodule));
        }

        var tracked = new List<TrackedFile>();
        foreach (var file in onDisk)
        {
            if (entries.Value.FirstOrDefault(entry => !entry.IsGitlink && spellings[file].Contains(entry.Path, StringComparer.OrdinalIgnoreCase))
                is { } entry)
            {
                tracked.Add(new TrackedFile(file, entry.Path));
            }
        }

        return Result<IReadOnlyList<TrackedFile>>.Success(tracked);
    }

    // The spellings of `path` (below .tenet, or .tenet itself): those of its folder, each joined to its name and to its
    // short name. Kept in `known`, so each short name is asked once.
    private Result<string[]> Spellings(string path, Dictionary<string, string[]> known)
    {
        if (known.TryGetValue(path, out var cached))
        {
            return Result<string[]>.Success(cached);
        }

        var shortName = shortNames.Of(Path.GetFullPath(Path.Combine(repoRoot, path)));
        if (!shortName.IsSuccess)
        {
            return Result<string[]>.Failure(shortName.Error);
        }

        var slash = path.LastIndexOf('/');
        string[] names = [path[(slash + 1)..], .. shortName.Value is null ? [] : new[] { shortName.Value }];
        string[] spelled;
        if (slash < 0)
        {
            spelled = names;
        }
        else
        {
            var parent = Spellings(path[..slash], known);
            if (!parent.IsSuccess)
            {
                return parent;
            }

            spelled = [.. parent.Value.SelectMany(folder => names.Select(name => $"{folder}/{name}"))];
        }

        known[path] = spelled;
        return Result<string[]>.Success(spelled);
    }

    private static void ThrowIfOutsideTenet(IReadOnlyList<string> paths, string parameterName)
    {
        if (paths.FirstOrDefault(path => !path.StartsWith(TenetFolder.Name + "/", StringComparison.Ordinal)) is { } outside)
        {
            throw new ArgumentException($"{outside} is not below {TenetFolder.Name}/.", parameterName);
        }
    }

    private static bool HasGit(string folder)
    {
        var git = Path.Combine(folder, ".git");
        return Directory.Exists(git) || File.Exists(git);
    }

    private static Error InSubmodule(string folder) => new(
        ErrorCode.ConfigInvalid,
        $"{folder} is a git submodule or nested repository, so its files may come from someone else's commit. A repository is untrusted, so Tenet does not use them; make {folder} a plain folder of this repository (tenet init) and run Tenet again.");

    // A refusal; ConfigInvalid is exit 2 in a verb (SPEC.md §5.7), and uninstall reports it with exit 1 (§7.15).
    private static Result<IReadOnlyList<TrackedFile>> Refused(Error error) => Result<IReadOnlyList<TrackedFile>>.Failure(error);
}
