namespace Tenet.Agent.Corrections;

/// <summary>
/// Finds an edited region in the committed file (SPEC.md §7.2 "The same region"): the lines of a longest common
/// subsequence of the region's lines and the file's lines, compared ordinally. The span runs from the first to the last
/// matched file line, widened by the region's unmatched ends and clamped to the file, and is accepted only when at least
/// half the region's non-blank lines are matched; otherwise the region is gone. The subsequence is found with
/// Hunt–Szymanski, whose cost grows with the number of equal line pairs, not with the product of the two lengths, so a
/// small region in a large file stays cheap; a search with more equal line pairs than a limit is not run (DECISIONS
/// P2-29 (g)).
/// </summary>
internal static class RegionLocator
{
    /// <summary>
    /// The region's span in <paramref name="fileLines"/>, or null when the region is gone or, with
    /// <paramref name="tooLarge"/> set, when the two share more than <paramref name="maxEqualLinePairs"/> equal line pairs.
    /// </summary>
    public static LineSpan? Find(IReadOnlyList<string> regionLines, IReadOnlyList<string> fileLines, long maxEqualLinePairs, out bool tooLarge)
    {
        var positions = Positions(fileLines);
        tooLarge = EqualLinePairs(regionLines, positions) > maxEqualLinePairs;
        if (tooLarge)
        {
            return null;
        }

        var matches = LongestCommonSubsequence(regionLines, positions);
        var nonBlank = regionLines.Count(line => !string.IsNullOrWhiteSpace(line));
        var matchedNonBlank = matches.Count(match => !string.IsNullOrWhiteSpace(regionLines[match.Region]));
        if (matchedNonBlank == 0 || 2 * matchedNonBlank < nonBlank)
        {
            return null;
        }

        // DECISIONS P2-29 (f): widened by the region's unmatched ends, so a changed first or last line is compared with
        // the committed line in its place rather than read as deleted.
        var unmatchedBefore = matches[0].Region;
        var unmatchedAfter = regionLines.Count - 1 - matches[^1].Region;
        return new LineSpan(
            Math.Max(0, matches[0].File - unmatchedBefore),
            Math.Min(fileLines.Count - 1, matches[^1].File + unmatchedAfter));
    }

    // The (region line, file line) pairs of one longest common subsequence, in order. For each region line, its equal
    // file lines are visited from the last to the first, so two of them never extend the same subsequence.
    private static List<(int Region, int File)> LongestCommonSubsequence(
        IReadOnlyList<string> region, Dictionary<string, List<int>> positions)
    {
        // thresholds[k]: the smallest file line that ends a common subsequence of length k + 1; tails[k]: that subsequence.
        var thresholds = new List<int>();
        var tails = new List<Match>();
        for (var i = 0; i < region.Count; i++)
        {
            if (!positions.TryGetValue(region[i], out var fileLinesOfI))
            {
                continue;
            }

            for (var p = fileLinesOfI.Count - 1; p >= 0; p--)
            {
                var j = fileLinesOfI[p];
                var k = thresholds.BinarySearch(j);
                if (k >= 0)
                {
                    continue;
                }

                k = ~k;
                var match = new Match(i, j, k > 0 ? tails[k - 1] : null);
                if (k == thresholds.Count)
                {
                    thresholds.Add(j);
                    tails.Add(match);
                }
                else
                {
                    thresholds[k] = j;
                    tails[k] = match;
                }
            }
        }

        var pairs = new List<(int Region, int File)>();
        for (var match = tails.Count > 0 ? tails[^1] : null; match is not null; match = match.Previous)
        {
            pairs.Add((match.Region, match.File));
        }

        pairs.Reverse();
        return pairs;
    }

    // Each file line's positions, by its text.
    private static Dictionary<string, List<int>> Positions(IReadOnlyList<string> file)
    {
        var positions = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var j = 0; j < file.Count; j++)
        {
            if (!positions.TryGetValue(file[j], out var list))
            {
                positions[file[j]] = list = [];
            }

            list.Add(j);
        }

        return positions;
    }

    // How many (region line, file line) pairs are equal: the work the search would do.
    private static long EqualLinePairs(IReadOnlyList<string> region, Dictionary<string, List<int>> positions)
    {
        long pairs = 0;
        foreach (var line in region)
        {
            pairs += positions.TryGetValue(line, out var list) ? list.Count : 0;
        }

        return pairs;
    }

    private sealed record Match(int Region, int File, Match? Previous);
}
