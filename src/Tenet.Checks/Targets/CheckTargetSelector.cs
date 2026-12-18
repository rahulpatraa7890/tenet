using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Checks.Targets;

/// <summary>
/// Picks the files and lines of <c>tenet check</c> from git (SPEC.md §7.8; DECISIONS W4-d T4.5 (1), (3), (7), (8), W4-f
/// T4.5-1), all through the hardened git client (R-SEC-10). <c>--changed</c>: the files of <c>git diff HEAD</c> plus the
/// untracked, non-ignored files, which are wholly changed (with no <c>HEAD</c>, only the untracked files); under
/// <c>--ci</c>, the diff is <c>HEAD^1..HEAD</c>, a real root commit is wholly changed and a shallow clone fails.
/// <c>--staged</c>: the files of the staged diff, filtered by its hunks; a file with unstaged changes too is read from the
/// index (a partly staged file over the 1 MiB snippet limit is skipped with a notice, DECISIONS T4.5-a9). <c>--all</c>: every tracked file, listed in pages, plus the untracked ones, every line. Only files that exist as
/// plain files with no link on their path are kept (a file read from the index needs no working-tree copy).
/// </summary>
public sealed class CheckTargetSelector
{
    /// <summary>The message of a shallow CI checkout (DECISIONS W4-f T4.5-1).</summary>
    public const string ShallowCheckout = "CI checkout is shallow; fetch at least 2 commits (fetch-depth: 2)";

    // The tracked listing of --all: pages of the 1 MiB ls-files limit (SPEC.md §7.13), and no cap on the number of files.
    private const int IndexPageBytes = 1024 * 1024;

    private readonly IGitClient git;
    private readonly IGitChanges changes;
    private readonly IGitUntrackedFiles untracked;
    private readonly TrackedFileListing trackedFiles;
    private readonly string repositoryRoot;

    /// <summary>A selector for the repository at <paramref name="repositoryRoot"/>.</summary>
    public CheckTargetSelector(IGitClient git, IGitChanges changes, IGitUntrackedFiles untracked, IGitIndexListing index, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(untracked);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        this.git = git;
        this.changes = changes;
        this.untracked = untracked;
        trackedFiles = new TrackedFileListing(index, repositoryRoot, IndexPageBytes, int.MaxValue);
        this.repositoryRoot = repositoryRoot;
    }

    /// <summary>
    /// The targets of <paramref name="mode"/>, narrowed to <paramref name="only"/> when it is given (repo-relative paths)
    /// and to the files <paramref name="include"/> accepts when it is given (pre-commit: the files some rule matches; under
    /// <c>--staged</c> a file it does not accept is dropped before its staged content is read, review F2); with
    /// <paramref name="changedLinesOnly"/> false every line of the selected files counts.
    /// </summary>
    public async Task<Result<CheckTargets>> SelectAsync(
        CheckMode mode, bool ci, bool changedLinesOnly, IReadOnlyList<string>? only, Func<string, bool>? include, CancellationToken cancellationToken)
    {
        bool Included(string file) => include is null || include(file);
        var selected = mode switch
        {
            CheckMode.Staged => await StagedAsync(Included, cancellationToken).ConfigureAwait(false),
            CheckMode.All => await AllAsync(cancellationToken).ConfigureAwait(false),
            _ => await ChangedAsync(ci, cancellationToken).ConfigureAwait(false),
        };
        if (!selected.IsSuccess)
        {
            return selected;
        }

        var targets = selected.Value;
        var folders = new Dictionary<string, bool>(StringComparer.Ordinal);
        var files = targets.Files
            .Distinct(StringComparer.Ordinal)
            .Where(file => only is null || only.Contains(file, StringComparer.Ordinal))
            .Where(Included)
            .Where(file => targets.StagedFiles.ContainsKey(file) || IsPlainFile(file, folders))
            .ToList();
        return Result<CheckTargets>.Success(new CheckTargets(
            files,
            changedLinesOnly ? targets.ChangedLines : null,
            targets.StagedFiles.Where(entry => files.Contains(entry.Key, StringComparer.Ordinal)).ToDictionary(StringComparer.Ordinal))
        {
            Notices = [.. targets.Notices.Where(notice => (only is null || only.Contains(notice.File, StringComparer.Ordinal)) && Included(notice.File))],
        });
    }

    private async Task<Result<CheckTargets>> ChangedAsync(bool ci, CancellationToken cancellationToken)
    {
        var diff = ci ? await CiDiffAsync(cancellationToken).ConfigureAwait(false) : await WorkingTreeDiffAsync(cancellationToken).ConfigureAwait(false);
        if (!diff.IsSuccess)
        {
            return Result<CheckTargets>.Failure(diff.Error);
        }

        // Under --ci only the commit counts (DECISIONS T4.5-a8): working-tree files are not part of it.
        IReadOnlyList<string> newFiles = [];
        if (!ci)
        {
            var listed = await UntrackedAsync(cancellationToken).ConfigureAwait(false);
            if (!listed.IsSuccess)
            {
                return Result<CheckTargets>.Failure(listed.Error);
            }

            newFiles = listed.Value;
        }

        // An untracked file has no hunk, so it is wholly changed.
        string[] files = [.. diff.Value.Select(hunk => hunk.File), .. newFiles];
        return Result<CheckTargets>.Success(new CheckTargets(files, ChangedLines.FromDiff(diff.Value, files, []), NoStagedFiles()));
    }

    // git diff HEAD; before the first commit there is nothing to compare with, so only untracked files count.
    private async Task<Result<IReadOnlyList<DiffHunk>>> WorkingTreeDiffAsync(CancellationToken cancellationToken)
    {
        var head = await git.HasHeadCommitAsync(cancellationToken).ConfigureAwait(false);
        if (!head.IsSuccess)
        {
            return Result<IReadOnlyList<DiffHunk>>.Failure(head.Error);
        }

        return head.Value ? await git.DiffAsync(IGitChanges.MaxDiffBytes, cancellationToken).ConfigureAwait(false) : Result<IReadOnlyList<DiffHunk>>.Success([]);
    }

    // HEAD^1..HEAD (W4-d T4.5 (1)); with no HEAD^1 a shallow clone fails and a real root is diffed against the empty tree.
    private async Task<Result<IReadOnlyList<DiffHunk>>> CiDiffAsync(CancellationToken cancellationToken)
    {
        var parent = await changes.CommitExistsAsync("HEAD^1", cancellationToken).ConfigureAwait(false);
        if (!parent.IsSuccess)
        {
            return Result<IReadOnlyList<DiffHunk>>.Failure(parent.Error);
        }

        if (!parent.Value)
        {
            var shallow = await changes.IsShallowAsync(cancellationToken).ConfigureAwait(false);
            if (!shallow.IsSuccess)
            {
                return Result<IReadOnlyList<DiffHunk>>.Failure(shallow.Error);
            }

            if (shallow.Value)
            {
                return Result<IReadOnlyList<DiffHunk>>.Failure(new Error(ErrorCode.GitFailed, ShallowCheckout));
            }
        }

        return await changes.CommitDiffAsync(parent.Value ? "HEAD^1" : null, "HEAD", cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<CheckTargets>> StagedAsync(Func<string, bool> included, CancellationToken cancellationToken)
    {
        var diff = await git.StagedDiffAsync(IGitChanges.MaxDiffBytes, cancellationToken).ConfigureAwait(false);
        if (!diff.IsSuccess)
        {
            return Result<CheckTargets>.Failure(diff.Error);
        }

        var unstaged = await changes.UnstagedDiffAsync(cancellationToken).ConfigureAwait(false);
        if (!unstaged.IsSuccess)
        {
            return Result<CheckTargets>.Failure(unstaged.Error);
        }

        // A file with no unstaged change is the same in the working tree. One with an unstaged change, or whose working-tree
        // copy is missing or not a plain file (the diff parser drops a deletion), is read from the index (DECISIONS T4.5-a5).
        // Files the caller does not want are dropped first, so their staged content is never read (review F2).
        var files = diff.Value.Select(hunk => hunk.File).Distinct(StringComparer.Ordinal).Where(included).ToList();
        var partlyStaged = unstaged.Value.Select(hunk => hunk.File).ToHashSet(StringComparer.Ordinal);
        var folders = new Dictionary<string, bool>(StringComparer.Ordinal);
        var staged = new Dictionary<string, string>(StringComparer.Ordinal);
        var skipped = new List<HitFilterNotice>();
        foreach (var file in files.Where(file => partlyStaged.Contains(file) || !IsPlainFile(file, folders)).ToList())
        {
            // Staged content over the 1 MiB snippet limit is skipped with a notice and the run goes on (DECISIONS T4.5-a9).
            var text = await changes.ShowStagedFileAsync(file, cancellationToken).ConfigureAwait(false);
            if (text.IsSuccess ? Encoding.UTF8.GetByteCount(text.Value) > ICheckEngine.MaxSnippetBytes : text.Error.Code == ErrorCode.ProcessOutputTooLarge)
            {
                files.Remove(file);
                skipped.Add(new HitFilterNotice(file, 0, $"could not check {file}: its staged content is over 1 MiB"));
                continue;
            }

            if (!text.IsSuccess)
            {
                return Result<CheckTargets>.Failure(text.Error);
            }

            staged.Add(file, text.Value);
        }

        return Result<CheckTargets>.Success(new CheckTargets(files, ChangedLines.FromDiff(diff.Value, files, []), staged) { Notices = skipped });
    }

    private async Task<Result<CheckTargets>> AllAsync(CancellationToken cancellationToken)
    {
        var tracked = await trackedFiles.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!tracked.IsSuccess)
        {
            return Result<CheckTargets>.Failure(tracked.Error);
        }

        if (!tracked.Value.Complete)
        {
            return Result<CheckTargets>.Failure(new Error(
                ErrorCode.ProcessOutputTooLarge, "not every tracked file could be listed (a folder's listing is over 1 MiB), so --all cannot check them all."));
        }

        var newFiles = await UntrackedAsync(cancellationToken).ConfigureAwait(false);
        if (!newFiles.IsSuccess)
        {
            return Result<CheckTargets>.Failure(newFiles.Error);
        }

        string[] files = [.. tracked.Value.Entries.Where(entry => !entry.IsGitlink).Select(entry => entry.Path), .. newFiles.Value];
        return Result<CheckTargets>.Success(new CheckTargets(files, null, NoStagedFiles()));
    }

    // The untracked, non-ignored files; a listing over its limit says what to do about it (review C1).
    private async Task<Result<IReadOnlyList<string>>> UntrackedAsync(CancellationToken cancellationToken)
    {
        var listed = await untracked.UntrackedAsync(cancellationToken).ConfigureAwait(false);
        return listed.IsSuccess || listed.Error.Code != ErrorCode.ProcessOutputTooLarge
            ? listed
            : Result<IReadOnlyList<string>>.Failure(new Error(
                ErrorCode.ProcessOutputTooLarge,
                "the list of untracked files is over 1 MiB; add build output, dependency and virtual environment folders to .gitignore, or commit the files."));
    }

    private static Dictionary<string, string> NoStagedFiles() => new(StringComparer.Ordinal);

    // A file that exists and is not a link, below folders none of which is a link (ast-grep must not read outside the
    // repository; R-SEC-9). Answers are kept per folder.
    private bool IsPlainFile(string file, Dictionary<string, bool> folders)
    {
        var info = new FileInfo(Path.Combine(repositoryRoot, file.Replace('/', Path.DirectorySeparatorChar)));
        return info.Exists && !IsLink(info) && FolderIsPlain(Path.GetDirectoryName(file.Replace('/', Path.DirectorySeparatorChar)), folders);
    }

    private bool FolderIsPlain(string? folder, Dictionary<string, bool> folders)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return true;
        }

        if (!folders.TryGetValue(folder, out var plain))
        {
            plain = !IsLink(new DirectoryInfo(Path.Combine(repositoryRoot, folder))) && FolderIsPlain(Path.GetDirectoryName(folder), folders);
            folders[folder] = plain;
        }

        return plain;
    }

    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
}
