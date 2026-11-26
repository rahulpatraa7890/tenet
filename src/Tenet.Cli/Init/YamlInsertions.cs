using Tenet.Core.Hooks;

namespace Tenet.Cli.Init;

/// <summary>
/// Lines to add to a YAML hook config at given positions. Every line gets Tenet's marker, and lines are only added,
/// never changed, so the file can be restored byte for byte (<see cref="MarkedLines"/>).
/// </summary>
internal sealed class YamlInsertions
{
    // Lines added at the same position keep the order they were added in.
    private readonly SortedDictionary<int, List<string>> byIndex = [];

    /// <summary>Adds <paramref name="lines"/> at <paramref name="index"/>, the start of a line or the end of the text.</summary>
    public void Add(int index, IEnumerable<string> lines)
    {
        var marked = lines.Select(line => line + " " + HookCommand.Marker).ToList();
        if (marked.Count == 0)
        {
            return;
        }

        if (!byIndex.TryGetValue(index, out var list))
        {
            byIndex[index] = list = [];
        }

        list.AddRange(marked);
    }

    /// <summary>The text with every added line in place, in the file's own line breaks.</summary>
    public string ApplyTo(string text)
    {
        var lineBreak = TextLines.LineBreakOf(text);
        foreach (var (index, lines) in byIndex.Reverse())
        {
            text = MarkedLines.Insert(text, index, lines, lineBreak);
        }

        return text;
    }
}
