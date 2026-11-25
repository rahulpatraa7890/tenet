using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Logging;

/// <summary>
/// Drops every line while <c>.tenet</c>, <c>.tenet/logs</c> or any log file is a symbolic link, junction or other
/// reparse point (SPEC.md §5.9, R-PAT-7): a link in an untrusted repository must not redirect log writes, or the
/// deletion of old logs, outside it. Checked before every write, because the repository can change at any time.
/// </summary>
internal sealed class LinkRefusingLogSink(string repoRoot, ILogSink inner) : ILogSink
{
    public void Write(Redacted<string> line)
    {
        if (!AnyLink())
        {
            inner.Write(line);
        }
    }

    public void Dispose() => inner.Dispose();

    private bool AnyLink()
    {
        var logs = new DirectoryInfo(LogFiles.LogsPath(repoRoot));
        if (IsLink(new DirectoryInfo(Path.Combine(repoRoot, LogFiles.TenetFolder))) || IsLink(logs))
        {
            return true;
        }

        return logs.Exists && logs.EnumerateFiles(LogFiles.SearchPattern).Any(IsLink);
    }

    // LinkTarget also catches a dangling link; a path that does not exist reports every attribute bit, so the
    // attribute is read only for one that exists.
    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
}
