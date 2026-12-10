using Microsoft.Extensions.Logging;
using Tenet.Capture.Sync;
using Tenet.Core.Capture;
using Tenet.Core.Storage;

namespace Tenet.Capture.History;

/// <summary>
/// Finds the Claude Code transcripts that already exist for a repository (SPEC.md §7.18; owner decisions P2-12 and
/// P2-12a): the <c>*.jsonl</c> files directly in the folders of <c>&lt;claude&gt;/projects/</c> whose name matches the
/// encoded repository root, whose recorded cwd is the root or a folder inside it. The folder can come from anyone, so
/// the listings are bounded (R-SEC-16), a link is never followed, and no other file under the Claude folder is opened.
/// </summary>
public sealed class HistoryTranscripts
{
    /// <summary>The most entries read from the projects folder (P2-12 (b)).</summary>
    public const int MaxProjectEntries = 10_000;

    /// <summary>The most transcript files read from one matching folder (P2-12 (b)).</summary>
    public const int MaxTranscriptsPerFolder = 10_000;

    private const string ProjectsFolder = "projects";
    private const string TranscriptPattern = "*.jsonl";
    private const string TranscriptExtension = ".jsonl";

    // Every entry is counted, hidden and system ones too, so the limit bounds the listing itself; links are skipped after.
    private static readonly EnumerationOptions Listing = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        MatchType = MatchType.Simple,
    };

    private readonly IClaudeHome claudeHome;
    private readonly ILogger<HistoryTranscripts> logger;
    private readonly int maxProjectEntries;
    private readonly int maxTranscriptsPerFolder;

    /// <summary>Creates a finder over the projects folder of <paramref name="claudeHome"/>.</summary>
    public HistoryTranscripts(IClaudeHome claudeHome, ILogger<HistoryTranscripts> logger)
        : this(claudeHome, logger, MaxProjectEntries, MaxTranscriptsPerFolder)
    {
    }

    /// <summary>For the limit tests: the same finder with smaller listing limits.</summary>
    internal HistoryTranscripts(IClaudeHome claudeHome, ILogger<HistoryTranscripts> logger, int maxProjectEntries, int maxTranscriptsPerFolder)
    {
        ArgumentNullException.ThrowIfNull(claudeHome);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxProjectEntries, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTranscriptsPerFolder, 1);
        this.claudeHome = claudeHome;
        this.logger = logger;
        this.maxProjectEntries = maxProjectEntries;
        this.maxTranscriptsPerFolder = maxTranscriptsPerFolder;
    }

    /// <summary>
    /// The transcripts of the repository at <paramref name="repoRoot"/>; none when the Claude Code folder is not known
    /// (SPEC.md §6, <c>IClaudeHome</c>).
    /// </summary>
    public IReadOnlyList<HistoryTranscript> Find(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        if (claudeHome.Folder is not { } claude)
        {
            return [];
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoRoot));
        var encoded = ClaudeProjectFolder.Encode(root);
        var found = new List<HistoryTranscript>();
        foreach (var folder in List(Path.Combine(claude, ProjectsFolder), maxProjectEntries, "*", HistoryLog.ProjectsListingStopped))
        {
            if (folder is not DirectoryInfo directory || !ClaudeProjectFolder.Matches(directory.Name, encoded))
            {
                continue;
            }

            foreach (var file in List(directory.FullName, maxTranscriptsPerFolder, TranscriptPattern, HistoryLog.TranscriptListingStopped))
            {
                if (file is FileInfo transcript
                    && transcript.Extension.Equals(TranscriptExtension, StringComparison.Ordinal)
                    && SessionIdOf(transcript) is { } sessionId
                    && TranscriptLocation.IsUnderProjects(claude, transcript.FullName)
                    && StartIfInside(root, transcript, sessionId) is { } start)
                {
                    found.Add(new HistoryTranscript(transcript.FullName, sessionId, start.FirstTimestamp));
                }
            }
        }

        return found;
    }

    // Claude Code names a transcript after its session id. The name is checked before the file is opened, and a name that
    // is not a session id is never logged (SPEC.md §6, R-ERR-5).
    private string? SessionIdOf(FileInfo transcript)
    {
        var name = Path.GetFileNameWithoutExtension(transcript.Name);
        if (KeyFormat.CheckSessionId(name) is null)
        {
            return name;
        }

        HistoryLog.NotASessionId(logger);
        return null;
    }

    // SPEC.md §7.18: the encoded folder name also matches a sibling such as repo-old, so the recorded cwd decides.
    private TranscriptStart? StartIfInside(string root, FileInfo transcript, string sessionId)
    {
        if (TranscriptCwd.Find(transcript.FullName) is not { } start)
        {
            HistoryLog.NoCwd(logger, sessionId, TranscriptCwd.MaxLines);
            return null;
        }

        try
        {
            return IsAtOrInside(root, start.Cwd) ? start : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
        {
            // A hostile cwd (a NUL character, a length past any path) cannot be resolved; it is never echoed (R-ERR-5).
            HistoryLog.CwdUnusable(logger, sessionId);
            return null;
        }
    }

    // The cwd is data: it must be fully qualified, and once "." and ".." are resolved, the root or a folder inside it,
    // compared in the letter-case rules of the file system (P2-12 (a)).
    private static bool IsAtOrInside(string root, string cwd)
    {
        if (!Path.IsPathFullyQualified(cwd))
        {
            return false;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cwd));
        var comparison = ClaudeProjectFolder.PathComparison;
        return full.Equals(root, comparison)
            || (full.StartsWith(root, comparison) && full.Length > root.Length && full[root.Length] == Path.DirectorySeparatorChar);
    }

    // The entries of `folder`, at most `limit` (one more is logged and not used), links left out, in name order.
    private List<FileSystemInfo> List(string folder, int limit, string pattern, Action<ILogger, int> stopped)
    {
        var entries = new List<FileSystemInfo>();
        try
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos(pattern, Listing))
            {
                if (entries.Count == limit)
                {
                    stopped(logger, limit);
                    break;
                }

                entries.Add(entry);
            }
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            HistoryLog.ListingFailed(logger);
        }

        entries.RemoveAll(IsLink);
        entries.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        return entries;
    }

    // LinkTarget also catches a dangling link; the attribute catches other reparse points such as a junction's kin.
    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
