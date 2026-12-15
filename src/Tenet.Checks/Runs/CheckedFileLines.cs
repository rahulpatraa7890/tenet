using Tenet.Checks.HitFilters;
using Tenet.Core.Repository;

namespace Tenet.Checks.Runs;

/// <summary>
/// The lines of a checked file, read once from the working tree through <see cref="IGuardedFiles"/> with the 1 MiB limit of
/// <see cref="SuppressionFilter"/> (SPEC.md §7.8; DECISIONS W4-f T4.3-2, T4.3-4): a leading byte order mark is dropped and
/// each line loses its line end. Null when the file is missing, over the limit or unreadable.
/// </summary>
internal static class WorkingTreeLines
{
    /// <summary>The lines of the repo-relative, forward-slash <paramref name="file"/>, or null when it cannot be read.</summary>
    public static string[]? Read(IGuardedFiles files, string repositoryRoot, string file)
    {
        var path = Path.Combine(repositoryRoot, file.Replace('/', Path.DirectorySeparatorChar));
        var text = files.ReadText(repositoryRoot, path, SuppressionFilter.MaxFileBytes);
        if (!text.IsSuccess || text.Value is null)
        {
            return null;
        }

        var body = text.Value.StartsWith('\uFEFF') ? text.Value[1..] : text.Value;
        return [.. body.Split('\n').Select(line => line.TrimEnd('\r'))];
    }
}
