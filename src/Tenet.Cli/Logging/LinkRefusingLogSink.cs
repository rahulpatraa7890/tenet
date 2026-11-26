using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Logging;

/// <summary>
/// Drops every line when <c>.tenet</c>, <c>.tenet/logs</c> or any entry in <c>.tenet/logs</c> is a symbolic link,
/// junction or other reparse point, or when <c>.tenet/logs</c> holds more than <see cref="MaxEntries"/> entries
/// (SPEC.md §5.9, R-PAT-7): a link in an untrusted repository must not redirect log writes, or the deletion of old logs,
/// outside it, and a folder a repository crowded with entries must not slow every hook.
/// </summary>
internal sealed class LinkRefusingLogSink : ILogSink
{
    /// <summary>Tenet keeps at most 7 log files; more than this many entries is not Tenet's own folder (owner decision 2026-11-26).</summary>
    public const int MaxEntries = 32;

    private readonly ILogSink inner;

    // Checked once per sink, on the first write, so a log line never pays for a folder scan (R-PERF-1).
    private readonly Lazy<bool> refused;

    public LinkRefusingLogSink(string repoRoot, ILogSink inner)
        : this(repoRoot, inner, root => Refused(root, folder => folder.EnumerateFileSystemInfos()))
    {
    }

    // Tests pass a check that wraps Refused, to count how often it runs and how many entries it reads.
    internal LinkRefusingLogSink(string repoRoot, ILogSink inner, Func<string, bool> refuse)
    {
        this.inner = inner;
        refused = new Lazy<bool>(() => refuse(repoRoot));
    }

    public void Write(Redacted<string> line)
    {
        if (!refused.Value)
        {
            inner.Write(line);
        }
    }

    public void Dispose() => inner.Dispose();

    /// <summary>
    /// True when logging must be refused for <paramref name="repoRoot"/>. The entries of <c>.tenet/logs</c> come from
    /// <paramref name="list"/>; at most <see cref="MaxEntries"/> + 1 are read, and each is judged by the attributes the
    /// listing returned, without opening it. Any entry counts, not only names matching the log pattern.
    /// </summary>
    internal static bool Refused(string repoRoot, Func<DirectoryInfo, IEnumerable<FileSystemInfo>> list)
    {
        var logs = new DirectoryInfo(LogFiles.LogsPath(repoRoot));
        if (IsLink(new DirectoryInfo(Path.Combine(repoRoot, LogFiles.TenetFolder))) || IsLink(logs))
        {
            return true;
        }

        if (!logs.Exists)
        {
            return false;
        }

        var entries = 0;
        foreach (var entry in list(logs))
        {
            // The listing's own attributes: a link, a junction and a dangling link all carry ReparsePoint there.
            if (++entries > MaxEntries || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }
        }

        return false;
    }

    // For the two folders themselves: LinkTarget also catches a dangling link; a path that does not exist reports every
    // attribute bit, so the attribute is read only for one that exists.
    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
}
