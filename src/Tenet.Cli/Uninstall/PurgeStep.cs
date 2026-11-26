using Tenet.Cli.Init;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// <c>tenet uninstall --purge</c> (SPEC.md §7.15): also deletes the database <c>.tenet/tenet.db</c> (with SQLite's files
/// beside it) and the logs folder <c>.tenet/logs/</c>. As for the log files themselves (§5.9), a link at <c>.tenet</c>,
/// <c>.tenet/logs</c> or anything in it means nothing there is deleted.
/// </summary>
internal sealed class PurgeStep(GuardedDeletions deletions) : IUninstallStep
{
    private static readonly string[] DatabaseFiles = ["tenet.db", "tenet.db-wal", "tenet.db-shm", "tenet.db-journal"];

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken)
    {
        var tenet = Path.Combine(context.RepositoryRoot, ".tenet");
        var messages = new List<InitMessage>();
        foreach (var name in DatabaseFiles.Where(name => File.Exists(Path.Combine(tenet, name)) || IsLink(Path.Combine(tenet, name))))
        {
            var deleted = deletions.DeleteFile(context.RepositoryRoot, Path.Combine(tenet, name));
            messages.Add(deleted.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Deleted .tenet/{name}.")
                : new InitMessage(InitOutcome.Refused, deleted.Error.Message));
        }

        messages.Add(DeleteLogs(context.RepositoryRoot, Path.Combine(tenet, "logs")));
        return Task.FromResult<IReadOnlyList<InitMessage>>(messages);
    }

    private InitMessage DeleteLogs(string repositoryRoot, string logs)
    {
        if (!Directory.Exists(logs) && !IsLink(logs))
        {
            return new InitMessage(InitOutcome.Unchanged, "There is no .tenet/logs/ folder.");
        }

        if (GuardedFiles.Refuse(repositoryRoot, logs) is { } refused)
        {
            return new InitMessage(InitOutcome.Refused, refused.Message);
        }

        var entries = new DirectoryInfo(logs).GetFileSystemInfos();
        if (entries.FirstOrDefault(entry => entry is DirectoryInfo || GuardedFiles.IsLink(entry)) is { } odd)
        {
            return new InitMessage(
                InitOutcome.Refused,
                $"{odd.FullName} is a folder or a link, which Tenet never writes into .tenet/logs/, so Tenet deleted nothing there.");
        }

        foreach (var entry in entries)
        {
            var deleted = deletions.DeleteFile(repositoryRoot, entry.FullName);
            if (!deleted.IsSuccess)
            {
                return new InitMessage(InitOutcome.Refused, deleted.Error.Message);
            }
        }

        var removed = deletions.DeleteEmptyFolder(repositoryRoot, logs);
        return !removed.IsSuccess ? new InitMessage(InitOutcome.Refused, removed.Error.Message)
            : removed.Value ? new InitMessage(InitOutcome.Changed, "Deleted .tenet/logs/.")
            : new InitMessage(InitOutcome.Refused, "Kept .tenet/logs/: a file appeared in it while Tenet deleted the logs.");
    }

    private static bool IsLink(string path) => GuardedFiles.IsLink(Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path));
}
