using Tenet.Checks.HitFilters;
using Tenet.Core.Repository;

namespace Tenet.Checks.Runs;

/// <summary>
/// The lines of a checked file (SPEC.md §7.8; DECISIONS W4-f T4.3-2, T4.3-4, W4-d T4.5 (8)): its staged content when it
/// is checked from the index, else read once from the working tree through <see cref="IGuardedFiles"/> with the 1 MiB
/// limit of <see cref="SuppressionFilter"/>. A leading byte order mark is dropped and each line loses its line end. Null
/// when the working-tree file is missing, over the limit or unreadable.
/// </summary>
internal static class CheckedFileLines
{
    /// <summary>
    /// The lines of the repo-relative, forward-slash <paramref name="file"/>, from <paramref name="staged"/> when it holds
    /// the file, or null when it cannot be read.
    /// </summary>
    public static string[]? Read(IGuardedFiles files, string repositoryRoot, string file, IReadOnlyDictionary<string, string>? staged = null)
    {
        if (staged is not null && staged.TryGetValue(file, out var stagedText))
        {
            return Split(stagedText);
        }

        var path = Path.Combine(repositoryRoot, file.Replace('/', Path.DirectorySeparatorChar));
        var text = files.ReadText(repositoryRoot, path, SuppressionFilter.MaxFileBytes);
        return text.IsSuccess && text.Value is not null ? Split(text.Value) : null;
    }

    private static string[] Split(string text)
    {
        var body = text.StartsWith('\uFEFF') ? text[1..] : text;
        return [.. body.Split('\n').Select(line => line.TrimEnd('\r'))];
    }
}
