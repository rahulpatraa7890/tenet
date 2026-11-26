namespace Tenet.Capture.Ingest;

/// <summary>
/// The form in which an edited file's path is stored (R-CODE-10): relative to the repository root with forward
/// slashes. A file outside the root, or a path that is not fully qualified (its place is unknown), has none.
/// </summary>
internal static class RepoRelativePath
{
    /// <summary>The repo-relative path, or null when the file is not inside <paramref name="repoRoot"/>.</summary>
    public static string? Of(string repoRoot, string filePath)
    {
        if (!Path.IsPathFullyQualified(filePath))
        {
            return null;
        }

        var relative = Path.GetRelativePath(repoRoot, filePath);
        return IsInside(relative) ? relative.Replace(Path.DirectorySeparatorChar, '/') : null;
    }

    private static bool IsInside(string relative) =>
        !Path.IsPathRooted(relative)
        && relative != "."
        && relative != ".."
        && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
