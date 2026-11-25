using System.Globalization;

namespace Tenet.Core.Git;

/// <summary>
/// Reads the new-side changed ranges from <c>git diff</c> output with fixed <c>a/</c> and <c>b/</c> prefixes
/// (R-PAT-2). Lines inside a hunk are counted off by the hunk header, so content such as "+++ x" is never taken
/// for a file header.
/// </summary>
internal static class UnifiedDiffParser
{
    private const string NewFileHeader = "+++ ";
    private const string NewSidePrefix = "b/";
    private const string NoFile = "/dev/null";

    public static IReadOnlyList<DiffHunk> Parse(string diff)
    {
        var hunks = new List<DiffHunk>();
        string? file = null;
        int oldLeft = 0, newLeft = 0;
        foreach (var line in diff.Split('\n'))
        {
            if (oldLeft > 0 || newLeft > 0)
            {
                CountContentLine(line, ref oldLeft, ref newLeft);
            }
            else if (line.StartsWith("diff ", StringComparison.Ordinal))
            {
                file = null;
            }
            else if (line.StartsWith(NewFileHeader, StringComparison.Ordinal))
            {
                file = NewSidePath(line[NewFileHeader.Length..]);
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal) && TryReadHunkHeader(line, out var hunk))
            {
                (oldLeft, newLeft) = (hunk.OldCount, hunk.NewCount);
                if (file is not null)
                {
                    hunks.Add(new DiffHunk(file, hunk.NewStart, hunk.NewCount));
                }
            }
        }

        return hunks;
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

    private static string? NewSidePath(string text)
    {
        var path = text.StartsWith('"') ? GitPathUnquoter.Unquote(text) : text.TrimEnd('\t');
        return path is not null && path.StartsWith(NewSidePrefix, StringComparison.Ordinal) && path != NoFile
            ? path[NewSidePrefix.Length..]
            : null;
    }

    // "@@ -<old start>[,<old count>] +<new start>[,<new count>] @@ ..."; a missing count means 1.
    private static bool TryReadHunkHeader(string line, out (int OldCount, int NewStart, int NewCount) hunk)
    {
        hunk = default;
        var parts = line.Split(' ', 4);
        if (parts.Length < 3 || !TryReadRange(parts[1], '-', out _, out var oldCount)
            || !TryReadRange(parts[2], '+', out var newStart, out var newCount))
        {
            return false;
        }

        hunk = (oldCount, newStart, newCount);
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
