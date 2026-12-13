using System.Globalization;

namespace Tenet.Core.Git;

/// <summary>
/// Reads changed ranges from <c>git diff</c> output with fixed <c>a/</c> and <c>b/</c> prefixes (R-PAT-2). Lines inside a
/// hunk are counted off by the hunk header, so content such as "+++ x" is never taken for a file header.
/// </summary>
internal static class UnifiedDiffParser
{
    private const string OldFileHeader = "--- ";
    private const string NewFileHeader = "+++ ";
    private const string OldSidePrefix = "a/";
    private const string NewSidePrefix = "b/";
    private const string NoFile = "/dev/null";

    /// <summary>The new-side changed ranges, per file.</summary>
    public static IReadOnlyList<DiffHunk> Parse(string diff) =>
        [.. ParseLineChanges(diff)
            .Where(file => !file.Deleted)
            .SelectMany(file => file.Changes.Select(change => new DiffHunk(file.Path, change.NewStart, change.NewCount)))];

    /// <summary>
    /// Both sides of every hunk, per file in diff order (SPEC.md §7.6). A deleted file is named by its old path; a file
    /// with no hunk (binary, or a mode change) is left out.
    /// </summary>
    public static IReadOnlyList<FileLineChanges> ParseLineChanges(string diff)
    {
        var files = new List<FileLineChanges>();
        string? oldPath = null;
        string? newPath = null;
        List<LineChange>? changes = null;
        int oldLeft = 0, newLeft = 0;
        foreach (var line in diff.Split('\n'))
        {
            if (oldLeft > 0 || newLeft > 0)
            {
                CountContentLine(line, ref oldLeft, ref newLeft);
            }
            else if (line.StartsWith("diff ", StringComparison.Ordinal))
            {
                (oldPath, newPath, changes) = (null, null, null);
            }
            else if (line.StartsWith(OldFileHeader, StringComparison.Ordinal))
            {
                oldPath = SidePath(line[OldFileHeader.Length..], OldSidePrefix);
            }
            else if (line.StartsWith(NewFileHeader, StringComparison.Ordinal))
            {
                newPath = SidePath(line[NewFileHeader.Length..], NewSidePrefix);
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal) && TryReadHunkHeader(line, out var hunk))
            {
                (oldLeft, newLeft) = (hunk.OldCount, hunk.NewCount);
                if (changes is null && (newPath ?? oldPath) is { } path)
                {
                    changes = [];
                    files.Add(new FileLineChanges(path, newPath is null, changes));
                }

                changes?.Add(hunk);
            }
        }

        return files;
    }

    private static void CountContentLine(string line, ref int oldLeft, ref int newLeft)
    {
        switch (line.Length == 0 ? ' ' : line[0])
        {
            case '-':
                oldLeft--;
                break;
            case '+':
                newLeft--;
                break;
            case ' ':
                oldLeft--;
                newLeft--;
                break;
        }
    }

    private static string? SidePath(string text, string prefix)
    {
        var path = text.StartsWith('"') ? GitPathUnquoter.Unquote(text) : text.TrimEnd('\t');
        return path is not null && path.StartsWith(prefix, StringComparison.Ordinal) && path != NoFile
            ? path[prefix.Length..]
            : null;
    }

    // "@@ -<old start>[,<old count>] +<new start>[,<new count>] @@ ..."; a missing count means 1.
    private static bool TryReadHunkHeader(string line, out LineChange hunk)
    {
        hunk = new LineChange(0, 0, 0, 0);
        var parts = line.Split(' ', 4);
        if (parts.Length < 3 || !TryReadRange(parts[1], '-', out var oldStart, out var oldCount)
            || !TryReadRange(parts[2], '+', out var newStart, out var newCount))
        {
            return false;
        }

        hunk = new LineChange(oldStart, oldCount, newStart, newCount);
        return true;
    }

    private static bool TryReadRange(string text, char sign, out int start, out int count)
    {
        start = 0;
        count = 1;
        if (text.Length < 2 || text[0] != sign)
        {
            return false;
        }

        var range = text[1..].Split(',');
        return range.Length <= 2
            && int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out start)
            && (range.Length == 1 || int.TryParse(range[1], NumberStyles.None, CultureInfo.InvariantCulture, out count));
    }
}
