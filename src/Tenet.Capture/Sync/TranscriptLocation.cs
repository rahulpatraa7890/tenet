namespace Tenet.Capture.Sync;

/// <summary>
/// Where <c>tenet sync</c> may reopen a stored transcript (SPEC.md §7.1, defence in depth, owner decision 2026-11-26):
/// only under the Claude Code projects folder, compared after full normalisation in the operating system's letter-case
/// rules, with no <c>.</c> or <c>..</c> segment left (a verbatim <c>\?\</c> path is not normalised), and only when no
/// folder or file below the projects folder is a link. The check and the later open are not atomic; changing the path
/// in between needs write access to the projects folder, which is the user's own account.
/// </summary>
internal static class TranscriptLocation
{
    private const string ProjectsFolder = "projects";

    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    /// <summary>True when <paramref name="transcriptPath"/> lies under the projects folder of <paramref name="claudeFolder"/>.</summary>
    public static bool IsUnderProjects(string? claudeFolder, string transcriptPath)
    {
        if (claudeFolder is null || !Path.IsPathFullyQualified(transcriptPath))
        {
            return false;
        }

        var projects = Path.Combine(claudeFolder, ProjectsFolder);
        var relative = Path.GetRelativePath(projects, Path.GetFullPath(transcriptPath));
        if (Path.IsPathRooted(relative) || relative == ".")
        {
            return false;
        }

        // Any "." or ".." segment is refused, whatever it would resolve to.
        var parts = relative.Split(Separators);
        if (parts.Any(part => part is "." or ".." or ""))
        {
            return false;
        }

        // A link below the projects folder could point anywhere; the projects folder itself is the user's own choice.
        var current = projects;
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            FileSystemInfo entry = i < parts.Length - 1 ? new DirectoryInfo(current) : new FileInfo(current);
            if (IsLink(entry))
            {
                return false;
            }
        }

        return true;
    }

    // LinkTarget also catches a dangling link; a path that does not exist reports every attribute bit, so the attribute
    // is read only for one that exists.
    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
}
