namespace Tenet.Capture.Sync;

/// <summary>
/// Where <c>tenet sync</c> may reopen a stored transcript (SPEC.md §7.1, defence in depth, owner decision 2026-11-26):
/// only under the Claude Code projects folder, compared after full normalisation (a <c>..</c> escape is outside) in the
/// operating system's letter-case rules, and only when no folder or file below the projects folder is a link.
/// </summary>
internal static class TranscriptLocation
{
    private const string ProjectsFolder = "projects";

    /// <summary>True when <paramref name="transcriptPath"/> lies under the projects folder of <paramref name="claudeFolder"/>.</summary>
    public static bool IsUnderProjects(string? claudeFolder, string transcriptPath)
    {
        if (claudeFolder is null || !Path.IsPathFullyQualified(transcriptPath))
        {
            return false;
        }

        var projects = Path.Combine(claudeFolder, ProjectsFolder);
        var relative = Path.GetRelativePath(projects, Path.GetFullPath(transcriptPath));
        if (Path.IsPathRooted(relative)
            || relative is "." or ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return false;
        }

        // A link below the projects folder could point anywhere; the projects folder itself is the user's own choice.
        var parts = relative.Split(Path.DirectorySeparatorChar);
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
