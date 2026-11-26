namespace Tenet.Cli.Init;

/// <summary>A node of a <see cref="YamlOutline"/>: where it starts in the text and where its last content ends.</summary>
/// <param name="Start">Character index of the node's first character.</param>
internal abstract record YamlOutlineNode(int Start)
{
    /// <summary>Character index just after the node's last character of content (not counting trailing comments).</summary>
    public abstract int ContentEnd { get; }
}

/// <summary>A scalar, or an alias (<c>*name</c>): <paramref name="End"/> is just after its last character.</summary>
internal sealed record YamlOutlineScalar(int Start, int End, string Value) : YamlOutlineNode(Start)
{
    /// <summary>True for an alias to a node defined elsewhere in the file.</summary>
    public bool IsAlias { get; init; }

    /// <summary>True for a missing value (<c>key:</c> with nothing after it), which has no text of its own.</summary>
    public bool IsEmpty => !IsAlias && Value.Length == 0 && Start == End;

    /// <inheritdoc />
    public override int ContentEnd => End;
}

/// <summary>A key and its value in a mapping.</summary>
internal sealed record YamlOutlineEntry(YamlOutlineScalar Key, YamlOutlineNode Value)
{
    /// <summary>Just after the entry's last character: its value's, or its key's when the value is missing.</summary>
    public int ContentEnd => Value is YamlOutlineScalar { IsEmpty: true } ? Key.End : Value.ContentEnd;
}

/// <summary>A mapping; <paramref name="IsBlock"/> is false for the <c>{ … }</c> flow style.</summary>
internal sealed record YamlOutlineMapping(int Start, int End, bool IsBlock, IReadOnlyList<YamlOutlineEntry> Entries) : YamlOutlineNode(Start)
{
    private const string MergeKey = "<<";

    /// <summary>True when the mapping carries an anchor (<c>&amp;name</c>), so other nodes may share it.</summary>
    public bool HasAnchor { get; init; }

    /// <summary>
    /// True when the mapping shares content with other nodes: it has an anchor, a merge key (<c>&lt;&lt;</c>) or an alias
    /// as a value. Adding a key to it could change other nodes, or hide what a merge key brings in.
    /// </summary>
    public bool SharesContent =>
        HasAnchor || Entries.Any(entry => entry.Key.Value == MergeKey || entry.Value is YamlOutlineScalar { IsAlias: true });

    /// <inheritdoc />
    public override int ContentEnd => IsBlock && Entries.Count > 0 ? Entries[^1].ContentEnd : End;

    /// <summary>The value of <paramref name="key"/>, or null when the mapping has no such key.</summary>
    public YamlOutlineEntry? Find(string key) => Entries.FirstOrDefault(entry => entry.Key.Value == key);
}

/// <summary>A sequence; <paramref name="IsBlock"/> is false for the <c>[ … ]</c> flow style.</summary>
internal sealed record YamlOutlineSequence(int Start, int End, bool IsBlock, IReadOnlyList<YamlOutlineNode> Items) : YamlOutlineNode(Start)
{
    /// <summary>True when the sequence carries an anchor (<c>&amp;name</c>), so other nodes may share it.</summary>
    public bool HasAnchor { get; init; }

    /// <summary>True when the sequence shares content with other nodes: an anchor, or an alias as an item.</summary>
    public bool SharesContent => HasAnchor || Items.Any(item => item is YamlOutlineScalar { IsAlias: true });

    /// <inheritdoc />
    public override int ContentEnd => IsBlock && Items.Count > 0 ? Items[^1].ContentEnd : End;
}
