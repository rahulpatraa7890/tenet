namespace Tenet.Checks.RuleFiles;

/// <summary>
/// A <c>check.files</c> glob (SPEC.md §5.3; DECISIONS P3-1 e): repo-relative, so no leading <c>/</c>, no drive letter,
/// no <c>\</c> and no <c>..</c> segment; 1 to 256 characters with no control character. Returns the problem or null.
/// </summary>
internal static class RuleGlobs
{
    public static string? Check(string glob) =>
        glob.Length is 0 or > RuleFileLimits.MaxGlobLength ? $"must be 1 to {RuleFileLimits.MaxGlobLength} characters."
        : glob.Any(char.IsControl) ? "must hold no control character."
        : glob.Contains('\\', StringComparison.Ordinal) ? "must use '/' between folders, never '\\'."
        : glob[0] == '/' || (glob.Length >= 2 && char.IsAsciiLetter(glob[0]) && glob[1] == ':')
            ? "must be relative to the repository root, not an absolute path."
        : glob.Split('/').Contains("..", StringComparer.Ordinal) ? "must not hold a '..' segment, which leaves the repository."
        : null;
}
