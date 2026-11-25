using System.Text;
using System.Text.Json;

namespace Tenet.Cli.Init;

/// <summary>
/// New members and items to insert into the objects and arrays of a JSON file, written in the file's own indentation
/// and line breaks. Each insertion goes right after the container's last item (or right after its opening bracket when
/// it is empty), so removing exactly what was inserted gives the original bytes back (SPEC.md §7.15).
/// </summary>
internal sealed class JsonInsertions(byte[] utf8)
{
    private const string DefaultIndent = "  ";

    private readonly string text = Encoding.UTF8.GetString(utf8);
    private readonly List<(int Index, string Text)> insertions = [];

    /// <summary>Adds members to an object; each is a name and a writer of its value.</summary>
    public void AddMembers(JsonOutlineObject target, IReadOnlyList<(string Name, Action<Utf8JsonWriter> Value)> members) =>
        Add(target.Start, target.Members.Count == 0 ? null : (target.Members[0].NameStart, target.Members[^1].Value.End),
            members.Select(member => ("\"" + member.Name + "\": ", member.Value)).ToList());

    /// <summary>Adds items to an array; each is a writer of the item.</summary>
    public void AddItems(JsonOutlineArray target, IReadOnlyList<Action<Utf8JsonWriter>> items) =>
        Add(target.Start, target.Items.Count == 0 ? null : (target.Items[0].Start, target.Items[^1].End),
            items.Select(item => ("", item)).ToList());

    /// <summary>The file with every insertion in place.</summary>
    public byte[] ApplyTo()
    {
        var result = utf8.ToList();
        foreach (var (index, inserted) in insertions.OrderByDescending(insertion => insertion.Index))
        {
            result.InsertRange(index, Encoding.UTF8.GetBytes(inserted));
        }

        return [.. result];
    }

    // `existing` is the start of the first item and the end of the last, or null for an empty container.
    private void Add(int containerStart, (int FirstStart, int LastEnd)? existing, List<(string Prefix, Action<Utf8JsonWriter> Value)> items)
    {
        var lineBreak = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var unit = IndentUnit();
        var builder = new StringBuilder();
        if (existing is { } range)
        {
            // Items laid out one per line get the first item's indentation; a one-line container stays on one line.
            var before = LineBefore(CharIndex(range.FirstStart));
            var pretty = before.All(char.IsWhiteSpace);
            foreach (var (prefix, value) in items)
            {
                builder.Append(',').Append(pretty ? lineBreak + before : " ").Append(prefix).Append(Render(value, pretty ? before : null, unit, lineBreak));
            }

            insertions.Add((range.LastEnd, builder.ToString()));
            return;
        }

        var indent = LeadingWhitespace(LineBefore(CharIndex(containerStart))) + unit;
        for (var i = 0; i < items.Count; i++)
        {
            builder.Append(i == 0 ? "" : ",").Append(lineBreak).Append(indent).Append(items[i].Prefix).Append(Render(items[i].Value, indent, unit, lineBreak));
        }

        insertions.Add((containerStart + 1, builder.ToString()));
    }

    // The value as JSON: indented by `unit` and starting each later line with `indent`, or on one line when indent is null.
    private static string Render(Action<Utf8JsonWriter> value, string? indent, string unit, string lineBreak)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
               {
                   Indented = indent is not null,
                   IndentCharacter = unit[0],
                   IndentSize = unit.Length,
                   NewLine = lineBreak,
               }))
        {
            value(writer);
        }

        var json = Encoding.UTF8.GetString(buffer.ToArray());
        return indent is null ? json : json.Replace(lineBreak, lineBreak + indent, StringComparison.Ordinal);
    }

    // The file's indentation step: the leading whitespace of its first indented line, else two spaces.
    private string IndentUnit()
    {
        foreach (var line in text.Split('\n').Skip(1))
        {
            var leading = LeadingWhitespace(line);
            if (leading.Length > 0 && leading.Length < line.TrimEnd('\r').Length)
            {
                return leading[0] == '\t' ? "\t" : new string(' ', Math.Min(leading.Count(c => c == ' '), 8));
            }
        }

        return DefaultIndent;
    }

    private string LineBefore(int charIndex) => text[(text.LastIndexOf('\n', Math.Max(charIndex - 1, 0)) + 1)..charIndex];

    private int CharIndex(int byteIndex) => Encoding.UTF8.GetCharCount(utf8, 0, byteIndex);

    private static string LeadingWhitespace(string line) => line[..(line.Length - line.TrimStart(' ', '\t').Length)];
}
