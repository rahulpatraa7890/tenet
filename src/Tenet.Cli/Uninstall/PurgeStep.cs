using System.IO.Enumeration;
using Tenet.Cli.Init;
using Tenet.Core.Init;
using Tenet.Core.Repository;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// <c>tenet uninstall --purge</c> (SPEC.md §7.15): also deletes Tenet's own files, and only those: the database
/// <c>.tenet/tenet.db*</c> (with SQLite's files beside it) and the log files <c>tenet-*.log</c> in <c>.tenet/logs/</c>,
/// then that folder when nothing else is in it. A link is never deleted or followed: a link at <c>.tenet</c> or
/// <c>.tenet/logs</c>, or one named like Tenet's file, is reported and kept (§5.9). A repository could commit such a
/// file (§5.7), so <see cref="CommittedFileGuard"/> decides: a file git tracks under any spelling (8.3 short names
/// included) is reported and kept; when <c>.tenet</c> or <c>.tenet/logs</c> is a submodule or nested repository (also
/// with no log file in it), or git or a short name cannot answer, nothing is deleted, not even an empty
/// <c>.tenet/logs</c> (fail closed).
/// </summary>
internal sealed class PurgeStep(GuardedDeletions deletions, CommittedFileGuard committedFiles) : IUninstallStep
{
    private const string DatabasePattern = "tenet.db*";
    private const string LogPattern = "tenet-*.log";

    // SPEC.md §7.15 (owner decision 2026-12-08, R-SEC-16): at most this many entries are read from each folder, as for
    // the logs folder in §5.9; a folder with more is not purged at all.
    private const int MaxEntries = 32;

    // Always asked about, even with no log file in it: a submodule or nested repository there purges nothing (owner
    // decision 2026-12-08), and the folder is then kept as it is.
    private const string LogsFolder = TenetFolder.Name + "/logs";

    /// <inheritdoc />
    public async Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken)
    {
        var tenet = Path.Combine(context.RepositoryRoot, TenetFolder.Name);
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

        var files = Candidates(context.RepositoryRoot, tenet, DatabasePattern, messages)
            .Concat(Candidates(context.RepositoryRoot, logs, LogPattern, messages))
            .ToList();
        var tracked = await committedFiles.TrackedAsync(files, [LogsFolder], cancellationToken).ConfigureAwait(false);
        if (!tracked.IsSuccess)
        {
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                $"{tracked.Error.Message} --purge deleted nothing" + (files.Count > 0 ? $" and kept {string.Join(", ", files)}." : ".")));
            return messages;
        }

        foreach (var file in files)
        {
            if (tracked.Value.FirstOrDefault(entry => entry.File == file) is { } committed)
            {
                messages.Add(new InitMessage(
                    InitOutcome.Refused,
                    $"{committed.IndexPath} is tracked by git, so {file} may come from someone else's commit rather than from Tenet on "
                    + $"this machine; Tenet kept it. Untrack it with `git rm --cached -- {committed.IndexPath}`."));
                continue;
            }

            var deleted = deletions.DeleteFile(context.RepositoryRoot, Path.Combine(context.RepositoryRoot, file));
            messages.Add(deleted.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Deleted {file}.")
                : new InitMessage(InitOutcome.Refused, deleted.Error.Message));
        }

        if (Directory.Exists(logs))
        {
            var removed = deletions.DeleteEmptyFolder(context.RepositoryRoot, logs);
            messages.Add(!removed.IsSuccess ? new InitMessage(InitOutcome.Refused, removed.Error.Message)
                : removed.Value ? new InitMessage(InitOutcome.Changed, "Deleted .tenet/logs/.")
                : new InitMessage(InitOutcome.Note, "Kept .tenet/logs/: files Tenet did not delete are in it."));
        }

        return messages;
    }

    // The plain files in `folder` whose names match `pattern`, repository-relative with '/', in ordinal order (R-CODE-12);
    // a folder or a link with such a name is reported and kept. At most MaxEntries + 1 entries of any name are read; a
    // folder with more gives no candidate and is reported.
    private static List<string> Candidates(string repositoryRoot, string folder, string pattern, List<InitMessage> messages)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var listed = new DirectoryInfo(folder).EnumerateFileSystemInfos().Take(MaxEntries + 1).ToList();
        if (listed.Count > MaxEntries)
        {
            var name = Path.GetRelativePath(repositoryRoot, folder).Replace('\\', '/');
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                FormattableString.Invariant($"{name} holds more than {MaxEntries} entries, more than Tenet ever writes there, so --purge deleted nothing in it.")));
            return [];
        }

        var files = new List<string>();
        foreach (var entry in listed
                     .Where(entry => FileSystemName.MatchesSimpleExpression(pattern, entry.Name, ignoreCase: OperatingSystem.IsWindows()))
                     .OrderBy(entry => entry.Name, StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(repositoryRoot, entry.FullName).Replace('\\', '/');
            if (entry is DirectoryInfo || GuardedFiles.IsLink(entry))
            {
                messages.Add(new InitMessage(InitOutcome.Refused, $"{relative} is a folder or a link, not a file Tenet writes, so Tenet kept it."));
                continue;
            }

            files.Add(relative);
        }

        return files;
    }

    private static bool IsLink(string path) => GuardedFiles.IsLink(Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path));
}
