using Tenet.Cli.Init;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// <c>tenet uninstall --purge</c> (SPEC.md §7.15): also deletes Tenet's own files, and only those: the database
/// <c>.tenet/tenet.db*</c> (with SQLite's files beside it) and the log files <c>tenet-*.log</c> in <c>.tenet/logs/</c>,
/// then that folder when nothing else is in it. A link is never deleted or followed: a link at <c>.tenet</c> or
/// <c>.tenet/logs</c>, or one named like Tenet's file, is reported and kept (§5.9).
/// </summary>
internal sealed class PurgeStep(GuardedDeletions deletions) : IUninstallStep
{
    private const string DatabasePattern = "tenet.db*";
    private const string LogPattern = "tenet-*.log";

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken)
    {
        var tenet = Path.Combine(context.RepositoryRoot, ".tenet");
        var logs = Path.Combine(tenet, "logs");
        var messages = new List<InitMessage>();
        foreach (var folder in new[] { tenet, logs }.Where(folder => Directory.Exists(folder) || IsLink(folder)))
        {
            if (GuardedFiles.Refuse(context.RepositoryRoot, folder) is { } refused)
            {
                messages.Add(new InitMessage(InitOutcome.Refused, refused.Message));
                return Task.FromResult<IReadOnlyList<InitMessage>>(messages);
            }
        }

        messages.AddRange(Delete(context.RepositoryRoot, tenet, DatabasePattern));
        messages.AddRange(Delete(context.RepositoryRoot, logs, LogPattern));
        if (Directory.Exists(logs))
        {
            var removed = deletions.DeleteEmptyFolder(context.RepositoryRoot, logs);
            messages.Add(!removed.IsSuccess ? new InitMessage(InitOutcome.Refused, removed.Error.Message)
                : removed.Value ? new InitMessage(InitOutcome.Changed, "Deleted .tenet/logs/.")
                : new InitMessage(InitOutcome.Note, "Kept .tenet/logs/: other files are in it, which are not Tenet's."));
        }

        return Task.FromResult<IReadOnlyList<InitMessage>>(messages);
    }

    // Deletes the plain files in `folder` whose names match `pattern`; one that is a link or a folder is reported and kept.
    private IEnumerable<InitMessage> Delete(string repositoryRoot, string folder, string pattern)
    {
        if (!Directory.Exists(folder))
        {
            yield break;
        }

        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos(pattern))
        {
            var relative = Path.GetRelativePath(repositoryRoot, entry.FullName).Replace('\\', '/');
            if (entry is DirectoryInfo || GuardedFiles.IsLink(entry))
            {
                yield return new InitMessage(InitOutcome.Refused, $"{relative} is a folder or a link, not a file Tenet writes, so Tenet kept it.");
                continue;
            }

            var deleted = deletions.DeleteFile(repositoryRoot, entry.FullName);
            yield return deleted.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Deleted {relative}.")
                : new InitMessage(InitOutcome.Refused, deleted.Error.Message);
        }
    }

    private static bool IsLink(string path) => GuardedFiles.IsLink(Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path));
}
