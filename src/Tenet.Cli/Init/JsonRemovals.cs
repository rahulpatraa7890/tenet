namespace Tenet.Cli.Init;

/// <summary>
/// Takes members or items out of a JSON file's bytes, each with the separator <see cref="JsonInsertions"/> put in front
/// of it, so removing what was inserted gives the original bytes back (SPEC.md §7.15). Only white space and one comma
/// may lie between a removed node and its neighbour, and no comment inside a removed node (a member from its name to the
/// end of its value); anything else makes the removal refuse, so no byte of the developer's own is lost. All byte
/// ranges come from one outline and are cut in one pass.
/// </summary>
internal static class JsonRemovals
{
    /// <summary>The byte ranges that remove members <paramref name="indices"/> of <paramref name="target"/>, or null when they cannot be removed cleanly.</summary>
    public static IReadOnlyList<(int From, int To)>? Members(byte[] utf8, JsonOutlineObject target, IReadOnlySet<int> indices) =>
        Ranges(utf8, target.Start, [.. target.Members.Select(member => (member.NameStart, member.Value.End))], indices);

    /// <summary>The byte ranges that remove items <paramref name="indices"/> of <paramref name="target"/>, or null when they cannot be removed cleanly.</summary>
    public static IReadOnlyList<(int From, int To)>? Items(byte[] utf8, JsonOutlineArray target, IReadOnlySet<int> indices) =>
        Ranges(utf8, target.Start, [.. target.Items.Select(item => (item.Start, item.End))], indices);

    /// <summary>
    /// True when a comment lies inside <paramref name="node"/>. The outline skips comments, so a node can look exactly like
    /// one Tenet writes and still hold the developer's own text; such a node is not removed.
    /// </summary>
    public static bool HasComment(byte[] utf8, JsonOutlineNode node) => HasComment(utf8, node.Start, node.End);

    /// <summary>The bytes without <paramref name="ranges"/>, which must not overlap.</summary>
    public static byte[] Cut(byte[] utf8, IEnumerable<(int From, int To)> ranges)
    {
        var result = new List<byte>(utf8.Length);
        var position = 0;
        foreach (var (from, to) in ranges.OrderBy(range => range.From))
        {
            result.AddRange(utf8.AsSpan(position, from - position));
            position = to;
        }

        result.AddRange(utf8.AsSpan(position));
        return [.. result];
    }

    // The same bytes as removing the nodes one at a time from the last: a node after another goes with the comma before
    // it (where JsonInsertions puts an added node); when every node goes, the space after the opening bracket goes too;
    // a leading run of removed nodes goes with the comma and space up to the first kept one.
    private static List<(int From, int To)>? Ranges(byte[] utf8, int containerStart, IReadOnlyList<(int Start, int End)> nodes, IReadOnlySet<int> indices)
    {
        var ranges = new List<(int From, int To)>();
        if (indices.Count == 0)
        {
            return ranges;
        }

        // A removed node goes whole, with every byte inside it: a comment there is the developer's.
        if (indices.Any(index => HasComment(utf8, nodes[index].Start, nodes[index].End)))
        {
            return null;
        }

        var firstKept = Enumerable.Range(0, nodes.Count).FirstOrDefault(index => !indices.Contains(index), -1);
        if (firstKept < 0)
        {
            return IsSeparator(Gap(utf8, containerStart + 1, nodes[0].Start), comma: false)
                   && Enumerable.Range(1, nodes.Count - 1).All(index => IsSeparator(Gap(utf8, nodes[index - 1].End, nodes[index].Start), comma: true))
                ? [(containerStart + 1, nodes[^1].End)]
                : null;
        }

        if (firstKept > 0)
        {
            if (!Enumerable.Range(1, firstKept).All(index => IsSeparator(Gap(utf8, nodes[index - 1].End, nodes[index].Start), comma: true)))
            {
                return null;
            }

            ranges.Add((nodes[0].Start, nodes[firstKept].Start));
        }

        foreach (var index in indices.Where(index => index > firstKept).Order())
        {
            if (!IsSeparator(Gap(utf8, nodes[index - 1].End, nodes[index].Start), comma: true))
            {
                return null;
            }

            ranges.Add((nodes[index - 1].End, nodes[index].End));
        }

        return ranges;
    }

    // True when a comment lies in utf8[from..to], which starts outside a string of JSON the outline accepted: there a
    // slash outside a string can only start a comment.
    private static bool HasComment(byte[] utf8, int from, int to)
    {
        var inString = false;
        for (var index = from; index < to; index++)
        {
            var value = utf8[index];
            if (inString)
            {
                if (value == (byte)'\\')
                {
                    index++;
                }
                else if (value == (byte)'"')
                {
                    inString = false;
                }
            }
            else if (value == (byte)'"')
            {
                inString = true;
            }
            else if (value == (byte)'/')
            {
                return true;
            }
        }

        return false;
    }

    private static ReadOnlySpan<byte> Gap(byte[] utf8, int from, int to) => utf8.AsSpan(from, to - from);

    // White space, with exactly one comma in it when `comma`.
    private static bool IsSeparator(ReadOnlySpan<byte> gap, bool comma)
    {
        var commas = 0;
        foreach (var value in gap)
        {
            if (value == (byte)',')
            {
                commas++;
            }
            else if (value is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                return false;
            }
        }

        return commas == (comma ? 1 : 0);
    }
}
