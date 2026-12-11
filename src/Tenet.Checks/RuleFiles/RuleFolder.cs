namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Reading the folders <c>.tenet/rules</c> and <c>.tenet/rules/tests</c>, which are untrusted (FR-19; SPEC.md §5.3,
/// §5.4): links are found without being followed, and a folder is listed only up to a limit.
/// </summary>
internal static class RuleFolder
{
    private static readonly EnumerationOptions Everything = new() { MatchType = MatchType.Simple, AttributesToSkip = 0, IgnoreInaccessible = false };

    /// <summary>
    /// True when <paramref name="entry"/> is a symbolic link, junction or other reparse point. LinkTarget also catches a
    /// dangling link; a path that does not exist reports every attribute bit, so the attribute is read only for one that exists.
    /// </summary>
    public static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));

    /// <summary>
    /// The entries of <paramref name="folder"/>, listing one past <paramref name="limit"/> at most, so a folder with a huge
    /// number of entries is never listed in full; more than <paramref name="limit"/> entries means the folder is refused.
    /// </summary>
    public static List<FileSystemInfo> ListUpTo(string folder, int limit) =>
        new DirectoryInfo(folder).EnumerateFileSystemInfos("*", Everything).Take(limit + 1).ToList();
}
