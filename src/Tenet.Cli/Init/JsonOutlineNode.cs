namespace Tenet.Cli.Init;

/// <summary>A node of a <see cref="JsonOutline"/>: byte positions of its first byte and just after its last.</summary>
internal abstract record JsonOutlineNode(int Start, int End);

/// <summary>A string, number, literal or null; <paramref name="Text"/> is the value of a string, else null.</summary>
internal sealed record JsonOutlineValue(int Start, int End, string? Text) : JsonOutlineNode(Start, End);

/// <summary>A member of an object: its name, where the name starts, and its value.</summary>
internal sealed record JsonOutlineMember(string Name, int NameStart, JsonOutlineNode Value);

/// <summary>An object and its members in text order.</summary>
internal sealed record JsonOutlineObject(int Start, int End, IReadOnlyList<JsonOutlineMember> Members) : JsonOutlineNode(Start, End)
{
    /// <summary>The first member named <paramref name="name"/>, or null.</summary>
    public JsonOutlineMember? Find(string name) => Members.FirstOrDefault(member => member.Name == name);
}

/// <summary>An array and its items in text order.</summary>
internal sealed record JsonOutlineArray(int Start, int End, IReadOnlyList<JsonOutlineNode> Items) : JsonOutlineNode(Start, End);
