using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Logging;

/// <summary>
/// Drops every line when <c>.tenet</c>, <c>.tenet/logs</c> or any entry in <c>.tenet/logs</c> is a symbolic link,
/// junction or other reparse point (SPEC.md §5.9, R-PAT-7): a link in an untrusted repository must not redirect log
/// writes, or the deletion of old logs, outside it.
/// </summary>
internal sealed class LinkRefusingLogSink : ILogSink
{
    private readonly ILogSink inner;

    // Checked once per sink, on the first write: a scan per line of a folder a repository has crowded with entries
    // would eat the hook's 2 s budget (R-PERF-1).
    private readonly Lazy<bool> refused;

    public LinkRefusingLogSink(string repoRoot, ILogSink inner)
        : this(repoRoot, inner, AnyLink)
    {
    }

    // Tests pass a check that wraps AnyLink, to count how often it runs.
    internal LinkRefusingLogSink(string repoRoot, ILogSink inner, Func<string, bool> anyLink)
    {
        this.inner = inner;
        refused = new Lazy<bool>(() => anyLink(repoRoot));
    }

    public void Write(Redacted<string> line)
    {
        if (!refused.Value)
        {
            inner.Write(line);
        }
    }

    public void Dispose() => inner.Dispose();

    // Any entry at all, not only names matching the log pattern, so no name or letter case slips past.
    internal static bool AnyLink(string repoRoot)
    {
        var logs = new DirectoryInfo(LogFiles.LogsPath(repoRoot));
        return IsLink(new DirectoryInfo(Path.Combine(repoRoot, LogFiles.TenetFolder)))
            || IsLink(logs)
            || (logs.Exists && logs.EnumerateFileSystemInfos().Any(IsLink));
    }

    // LinkTarget also catches a dangling link; a path that does not exist reports every attribute bit, so the
    // attribute is read only for one that exists.
    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
}
