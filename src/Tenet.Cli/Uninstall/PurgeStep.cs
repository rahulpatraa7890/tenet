using Tenet.Cli.Init;
using Tenet.Core.Git;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// <c>tenet uninstall --purge</c> (SPEC.md §7.15): also deletes Tenet's own files, and only those: the database
/// <c>.tenet/tenet.db*</c> (with SQLite's files beside it) and the log files <c>tenet-*.log</c> in <c>.tenet/logs/</c>,
/// then that folder when nothing else is in it. A link is never deleted or followed: a link at <c>.tenet</c> or
/// <c>.tenet/logs</c>, or one named like Tenet's file, is reported and kept (§5.9). A repository could commit such a
/// file (§5.7), so one that git tracks, or whose tracked state git cannot report, is reported and kept; when
/// <c>.tenet</c> or <c>.tenet/logs</c> is a submodule or nested repository, nothing is deleted (fail closed).
/// </summary>
internal sealed class PurgeStep(GuardedDeletions deletions, IGitClient git, NestedRepositoryCheck nestedRepository) : IUninstallStep
{
    private const string DatabasePattern = "tenet.db*";
    private const string LogPattern = "tenet-*.log";
    private const string TenetFolder = ".tenet";
    private const string LogsFolder = ".tenet/logs";

    /// <inheritdoc />
    public async Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken)
    {
        var tenet = Path.Combine(context.RepositoryRoot, TenetFolder);
        var logs = Path.Combine(tenet, "logs");
        var messages = new List<InitMessage>();
        foreach (var folder in new[] { tenet, logs }.Where(folder => Directory.Exists(folder) || IsLink(folder)))
        {
            if (GuardedFiles.Refuse(context.RepositoryRoot, folder) is { } refused)
            {
                messages.Add(new InitMessage(InitOutcome.Refused, refused.Message));
                return messages;
            }
        }

        foreach (var folder in new[] { TenetFolder, LogsFolder }.Where(folder => Directory.Exists(Path.Combine(context.RepositoryRoot, folder))))
        {
            if (await nestedRepository.ReasonAsync(context.RepositoryRoot, folder, cancellationToken).ConfigureAwait(false) is { } nested)
            {
                messages.Add(new InitMessage(InitOutcome.Refused, $"{nested}, so its files may come from someone else. --purge deleted nothing."));
                return messages;
            }
        }

        messages.AddRange(await DeleteAsync(context.RepositoryRoot, tenet, DatabasePattern, cancellationToken).ConfigureAwait(false));
        messages.AddRange(await DeleteAsync(context.RepositoryRoot, logs, LogPattern, cancellationToken).ConfigureAwait(false));
        if (Directory.Exists(logs))
        {
            var removed = deletions.DeleteEmptyFolder(context.RepositoryRoot, logs);
            messages.Add(!removed.IsSuccess ? new InitMessage(InitOutcome.Refused, removed.Error.Message)
                : removed.Value ? new InitMessage(InitOutcome.Changed, "Deleted .tenet/logs/.")
                : new InitMessage(InitOutcome.Note, "Kept .tenet/logs/: files Tenet did not delete are in it."));
        }

        return messages;
    }

    // Deletes the plain, untracked files in `folder` whose names match `pattern`; any other is reported and kept.
    private async Task<List<InitMessage>> DeleteAsync(string repositoryRoot, string folder, string pattern, CancellationToken cancellationToken)
    {
        var messages = new List<InitMessage>();
        if (!Directory.Exists(folder))
        {
            return messages;
        }

        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos(pattern).ToList())
        {
            var relative = Path.GetRelativePath(repositoryRoot, entry.FullName).Replace('\\', '/');
            if (entry is DirectoryInfo || GuardedFiles.IsLink(entry))
            {
                messages.Add(new InitMessage(InitOutcome.Refused, $"{relative} is a folder or a link, not a file Tenet writes, so Tenet kept it."));
                continue;
            }

            if (await TrackedAsync(relative, cancellationToken).ConfigureAwait(false) is { } tracked)
            {
                messages.Add(new InitMessage(InitOutcome.Refused, tracked));
                continue;
            }

            var deleted = deletions.DeleteFile(repositoryRoot, entry.FullName);
            messages.Add(deleted.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Deleted {relative}.")
                : new InitMessage(InitOutcome.Refused, deleted.Error.Message));
        }

        return messages;
    }

    // Null when git does not track the file; otherwise why Tenet keeps it.
    private async Task<string?> TrackedAsync(string relative, CancellationToken cancellationToken)
    {
        var tracked = await git.IsTrackedAsync(relative, cancellationToken).ConfigureAwait(false);
        return !tracked.IsSuccess ? $"Could not check whether git tracks {relative} ({tracked.Error.Message}), so Tenet kept it."
            : tracked.Value ? $"git tracks {relative}, so it may come from someone else's commit rather than from Tenet on this machine; "
                              + $"Tenet kept it. Untrack it with `git rm --cached {relative}`."
            : null;
    }

    private static bool IsLink(string path) => GuardedFiles.IsLink(Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path));
}
