namespace Tenet.Cli.Init;

/// <summary>A node of a <see cref="JsonOutline"/>: byte positions of its first byte and just after its last.</summary>
internal abstract record JsonOutlineNode(int Start, int End)
{
    /// <summary>The first member name used twice in one object at or below this node, or null.</summary>
    public abstract string? FirstDuplicateName();
}

/// <summary>
/// A string, number, literal or null: <paramref name="Text"/> is the value of a string, <paramref name="Literal"/> the
/// exact JSON text of anything else (<c>2</c>, <c>2.0</c>, <c>true</c>).
/// </summary>
internal sealed record JsonOutlineValue(int Start, int End, string? Text, string? Literal) : JsonOutlineNode(Start, End)
{
    /// <inheritdoc />
    public override string? FirstDuplicateName() => null;
}

/// <summary>A member of an object: its name, where the name starts, and its value.</summary>
internal sealed record JsonOutlineMember(string Name, int NameStart, JsonOutlineNode Value);

/// <summary>An object and its members in text order.</summary>
internal sealed record JsonOutlineObject(int Start, int End, IReadOnlyList<JsonOutlineMember> Members) : JsonOutlineNode(Start, End)
{
    /// <summary>The first member named <paramref name="name"/>, or null.</summary>
    public JsonOutlineMember? Find(string name) => Members.FirstOrDefault(member => member.Name == name);

    /// <summary>The first member name used twice in this object itself, or null.</summary>
    public string? DuplicateName() =>
        Members.GroupBy(member => member.Name, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1)?.Key;

    /// <inheritdoc />
    public override string? FirstDuplicateName() =>
        DuplicateName() ?? Members.Select(member => member.Value.FirstDuplicateName()).FirstOrDefault(name => name is not null);
}

/// <summary>An array and its items in text order.</summary>
internal sealed record JsonOutlineArray(int Start, int End, IReadOnlyList<JsonOutlineNode> Items) : JsonOutlineNode(Start, End)
{
    /// <inheritdoc />
    public override string? FirstDuplicateName() => Items.Select(item => item.FirstDuplicateName()).FirstOrDefault(name => name is not null);
}
