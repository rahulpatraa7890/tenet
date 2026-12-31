namespace Tenet.Hooks.Checks;

/// <summary>
/// The repository-relative path of a file an AI tool edited (DECISIONS W4-d T4.6 (6); R-SEC-9): forward slashes, never
/// empty or rooted, with no empty, <c>.</c> or <c>..</c> segment. A file outside the repository root has none. On Windows
/// the root is compared without regard to case, as the file system does.
/// </summary>
internal static class EditedFilePath
{
    /// <summary>The path of <paramref name="fullPath"/> below <paramref name="repoRoot"/>, or null when it is not below it.</summary>
    public static string? RelativeTo(string repoRoot, string fullPath)
    {
        var relative = Path.GetRelativePath(repoRoot, fullPath);
        if (Path.IsPathRooted(relative))
        {
            return null;
        }

        var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return segments.All(segment => segment is not ("" or "." or "..")) ? string.Join('/', segments) : null;
    }
}
