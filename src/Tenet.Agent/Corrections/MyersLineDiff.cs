namespace Tenet.Agent.Corrections;

/// <summary>
/// A hand-written Myers line diff (SPEC.md §7.2 "Line diff": no package and no <c>git diff --no-index</c>). Lines are
/// compared ordinally. The result is a shortest edit script, grouped into hunks of adjacent changed lines; the same
/// input always gives the same hunks. The work stops at an edit distance limit (DECISIONS P2-29 (g)), and each round
/// keeps only its own diagonals, so memory grows with the square of the edit distance, not with the input's length.
/// </summary>
internal static class MyersLineDiff
{
    /// <summary>
    /// The differing hunks between <paramref name="oldLines"/> and <paramref name="newLines"/>, in order, or null when
    /// more than <paramref name="maxEditDistance"/> lines would have to be removed or added.
    /// </summary>
    public static IReadOnlyList<LineHunk>? Hunks(IReadOnlyList<string> oldLines, IReadOnlyList<string> newLines, int maxEditDistance)
    {
        if (EqualPairs(oldLines, newLines, maxEditDistance) is not { } equal)
        {
            return null;
        }

        var hunks = new List<LineHunk>();
        int oldAt = 0, newAt = 0;
        foreach (var (oldIndex, newIndex) in equal.Append((oldLines.Count, newLines.Count)))
        {
            if (oldIndex > oldAt || newIndex > newAt)
            {
                hunks.Add(new LineHunk(oldAt, Slice(oldLines, oldAt, oldIndex), newAt, Slice(newLines, newAt, newIndex)));
            }

            oldAt = oldIndex + 1;
            newAt = newIndex + 1;
        }

        return hunks;
    }

    // The matched (old, new) line pairs of a shortest edit script, in order (Myers 1986, with the trace of V arrays
    // walked back from the end), or null past the limit. trace[d] holds V as it was before round d, for the diagonals
    // -d … d that round reads: trace[d][k + d] is V[k].
    private static List<(int Old, int New)>? EqualPairs(IReadOnlyList<string> a, IReadOnlyList<string> b, int maxEditDistance)
    {
        int n = a.Count, m = b.Count;
        var max = (int)Math.Min((long)n + m, maxEditDistance);
        var offset = max + 1;
        var v = new int[(2 * max) + 3];
        var trace = new List<int[]>();
        for (var d = 0; d <= max; d++)
        {
            trace.Add(v[(offset - d)..(offset + d + 1)]);
            for (var k = -d; k <= d; k += 2)
            {
                var x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                    ? v[offset + k + 1]
                    : v[offset + k - 1] + 1;
                var y = x - k;
                while (x < n && y < m && string.Equals(a[x], b[y], StringComparison.Ordinal))
                {
                    x++;
                    y++;
                }

                v[offset + k] = x;
                if (x >= n && y >= m)
                {
                    return Backtrack(trace, n, m, d);
                }
            }
        }

        return null;
    }

    private static List<(int Old, int New)> Backtrack(List<int[]> trace, int n, int m, int depth)
    {
        var pairs = new List<(int Old, int New)>();
        int x = n, y = m;
        for (var d = depth; d >= 0; d--)
        {
            var v = trace[d];
            var k = x - y;
            int prevK;
            if (d == 0)
            {
                prevK = k;
            }
            else
            {
                prevK = k == -d || (k != d && v[k - 1 + d] < v[k + 1 + d]) ? k + 1 : k - 1;
            }

            var prevX = d == 0 ? 0 : v[prevK + d];
            var prevY = d == 0 ? 0 : prevX - prevK;
            var snakeStartX = d == 0 ? 0 : (prevK == k + 1 ? prevX : prevX + 1);
            while (x > snakeStartX)
            {
                x--;
                y--;
                pairs.Add((x, y));
            }

            x = prevX;
            y = prevY;
        }

        pairs.Reverse();
        return pairs;
    }

    private static string[] Slice(IReadOnlyList<string> lines, int from, int to)
    {
        var slice = new string[to - from];
        for (var i = from; i < to; i++)
        {
            slice[i - from] = lines[i];
        }

        return slice;
    }
}
