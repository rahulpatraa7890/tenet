namespace Tenet.Cli.Init;

/// <summary>
/// Takes one member or item out of a JSON file's bytes with the separator <see cref="JsonInsertions"/> put in front of
/// it, so removing what was inserted gives the original bytes back (SPEC.md §7.15). Only white space and one comma may
/// lie between the node and its neighbour; anything else (a comment, say) makes the removal refuse, so no byte of the
/// developer's own is lost.
/// </summary>
internal static class JsonRemovals
{
    /// <summary>The bytes without member <paramref name="index"/> of <paramref name="target"/>, or null when it cannot be removed cleanly.</summary>
    public static byte[]? RemoveMember(byte[] utf8, JsonOutlineObject target, int index) =>
        Remove(utf8, target.Start, [.. target.Members.Select(member => (member.NameStart, member.Value.End))], index);

    /// <summary>The bytes without item <paramref name="index"/> of <paramref name="target"/>, or null when it cannot be removed cleanly.</summary>
    public static byte[]? RemoveItem(byte[] utf8, JsonOutlineArray target, int index) =>
        Remove(utf8, target.Start, [.. target.Items.Select(item => (item.Start, item.End))], index);

    // A node after another goes with the comma before it (where JsonInsertions puts an added item); a lone node goes with
    // the space after the opening bracket; a first node followed by others goes with the comma and space after it.
    private static byte[]? Remove(byte[] utf8, int containerStart, IReadOnlyList<(int Start, int End)> nodes, int index)
    {
        var (from, to, separated) = index > 0 ? (nodes[index - 1].End, nodes[index].End, true)
            : nodes.Count == 1 ? (containerStart + 1, nodes[0].End, false)
            : (nodes[0].Start, nodes[1].Start, true);
        var gap = index > 0 ? utf8.AsSpan(nodes[index - 1].End, nodes[index].Start - nodes[index - 1].End)
            : nodes.Count == 1 ? utf8.AsSpan(containerStart + 1, nodes[0].Start - containerStart - 1)
            : utf8.AsSpan(nodes[0].End, nodes[1].Start - nodes[0].End);
        return IsSeparator(gap, separated) ? [.. utf8.AsSpan(0, from), .. utf8.AsSpan(to)] : null;
    }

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
