namespace Tenet.Capture.Ingest;

/// <summary>
/// The form in which an edited file's path is stored (R-CODE-10): relative to the repository root with forward
/// slashes. A path outside the root has no relative form and keeps its full path, also with forward slashes.
/// </summary>
internal static class RepoRelativePath
{
    public static string Of(string repoRoot, string filePath)
    {
        if (Path.IsPathFullyQualified(filePath))
        {
            var relative = Path.GetRelativePath(repoRoot, filePath);
            if (IsInside(relative))
            {
                return WithForwardSlashes(relative);
            }
        }

        return WithForwardSlashes(filePath);
    }

    private static bool IsInside(string relative) =>
        !Path.IsPathRooted(relative)
        && relative != "."
        && relative != ".."
        && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static string WithForwardSlashes(string path) => path.Replace(Path.DirectorySeparatorChar, '/');
}
