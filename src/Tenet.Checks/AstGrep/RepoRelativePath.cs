namespace Tenet.Checks.AstGrep;

/// <summary>
/// Which repo-relative paths are passed to ast-grep (R-SEC-9; DECISIONS P3-2 i): a plain path below the repository root,
/// never empty or rooted, with no empty, <c>.</c> or <c>..</c> segment (either slash counts as a separator here), so it
/// cannot leave the root and ast-grep reports it back exactly as given.
/// </summary>
internal static class RepoRelativePath
{
    private static readonly char[] Separators = ['/', '\\'];

    public static bool IsCanonical(string path) =>
        !string.IsNullOrEmpty(path)
        && !Path.IsPathRooted(path)
        && path.Split(Separators).All(segment => segment is not ("" or "." or ".."));
}
