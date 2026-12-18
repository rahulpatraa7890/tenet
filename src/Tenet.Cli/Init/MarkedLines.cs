namespace Tenet.Cli.Init;

/// <summary>
/// Adds whole lines that end with Tenet's marker to a text file and never changes a byte that was there (SPEC.md
/// §7.11). Removing every marked line, with its line break, gives the original text back, and a marked last line with
/// no line break takes the one before it; that is how <c>tenet uninstall</c> restores a file byte for byte (§7.15).
/// </summary>
internal static class MarkedLines
{
    private static readonly string[] PosixShells = ["sh", "bash", "dash", "zsh", "ksh", "ash"];

    // A UTF-8 byte order mark that an editor may put before the #! line; it is not part of that line.
    private const char ByteOrderMark = (char)0xFEFF;

    /// <summary>
    /// Inserts <paramref name="line"/> into a hook script right after its <c>#!</c> line, or at the top when it has none
    /// (SPEC.md §7.11): a shell script exits with its last command's status, so an appended line could switch a failing
    /// hook off, and a script ending in <c>exit</c> or <c>exec</c> would never reach it.
    /// </summary>
    public static string InsertAfterInterpreterLine(string script, string line)
    {
        var start = ContentStart(script);
        if (!script.AsSpan(start).StartsWith("#!", StringComparison.Ordinal))
        {
            return Insert(script, start, [line], "\n");
        }

        var lineBreak = script.IndexOf('\n', start);
        return Insert(script, lineBreak < 0 ? script.Length : lineBreak + 1, [line], "\n");
    }

    /// <summary>
    /// Inserts <paramref name="line"/> into a husky hook script right after husky 8's loader line
    /// (<c>. "$(dirname -- "$0")/_/husky.sh"</c>), which runs the script again from that point and exits, or ends it at
    /// once when <c>HUSKY=0</c>; before the loader Tenet would run twice. Without a loader line, as
    /// <see cref="InsertAfterInterpreterLine"/>.
    /// </summary>
    public static string InsertAfterHuskyLoaderLine(string script, string line)
    {
        var index = 0;
        foreach (var current in script.Split('\n'))
        {
            var next = index + current.Length + 1;
            var trimmed = current.Trim();
            if (IsHuskyLoaderLine(trimmed))
            {
                return Insert(script, Math.Min(next, script.Length), [line], "\n");
            }

            index = next;
        }

        return InsertAfterInterpreterLine(script, line);
    }

    /// <summary>
    /// Inserts <paramref name="lines"/> at <paramref name="index"/>, which is the start of a line or the end of the text.
    /// At the end of text that has no final line break, the lines start on a new line and the last one has none.
    /// </summary>
    public static string Insert(string text, int index, IReadOnlyList<string> lines, string lineBreak)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, text.Length);
        var added = index == text.Length && text.Length > 0 && !text.EndsWith('\n')
            ? lineBreak + string.Join(lineBreak, lines)
            : string.Concat(lines.Select(line => line + lineBreak));
        return text.Insert(index, added);
    }

    /// <summary>
    /// True when a line starts (after its indentation) with <paramref name="start"/> followed by a space, and ends with
    /// Tenet's marker. A commented-out line, or one where the command comes after something else, does not count.
    /// </summary>
    public static bool HasMarkedLine(string text, string start) =>
        text.Split('\n').Any(line =>
        {
            var trimmed = line.Trim();
            return trimmed.EndsWith(" " + Core.Hooks.HookCommand.Marker, StringComparison.Ordinal)
                   && trimmed.StartsWith(start + " ", StringComparison.Ordinal);
        });

    /// <summary>
    /// <paramref name="text"/> without every line that is <paramref name="line"/> (ignoring surrounding spaces): the
    /// inverse of <see cref="Insert"/>, which takes the line's own line break, or the one before a last line without one.
    /// </summary>
    public static string RemoveTrimmedLines(string text, string line) =>
        string.Join('\n', text.Split('\n').Where(current => current.Trim() != line));

    /// <summary>Every line that ends with Tenet's marker, without its indentation and line break.</summary>
    public static IReadOnlyList<string> MarkedLinesOf(string text) =>
        [.. text.Split('\n').Select(line => line.Trim()).Where(line => line.EndsWith(" " + Core.Hooks.HookCommand.Marker, StringComparison.Ordinal))];

    /// <summary>
    /// What a YAML line says, for comparing a marked line with one Tenet writes: without indentation and marker, and with
    /// every run of spaces made one space (Tenet's own indentation after a list dash varies with the file).
    /// </summary>
    public static string ContentOf(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.EndsWith(" " + Core.Hooks.HookCommand.Marker, StringComparison.Ordinal))
        {
            trimmed = trimmed[..^(Core.Hooks.HookCommand.Marker.Length + 1)];
        }

        return string.Join(' ', trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// True when a shell line can be inserted safely: the script names a POSIX shell on its <c>#!</c> line, or has no such
    /// line (git and husky then run it with sh). A byte order mark before <c>#!</c> is skipped.
    /// </summary>
    public static bool IsShellScript(string text)
    {
        text = text[ContentStart(text)..];
        if (!text.StartsWith("#!", StringComparison.Ordinal))
        {
            return true;
        }

        var end = text.IndexOf('\n', StringComparison.Ordinal);
        var words = text[2..(end < 0 ? text.Length : end)].Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return false;
        }

        var program = Path.GetFileName(words[0]);
        if (program == "env")
        {
            program = words.Skip(1).FirstOrDefault(word => !word.StartsWith('-')) ?? "";
        }

        return PosixShells.Contains(program, StringComparer.Ordinal);
    }

    /// <summary>
    /// Removes every line that is exactly <paramref name="line"/>, with its LF or CRLF (<c>tenet uninstall</c>, SPEC.md
    /// §7.11, §7.15): a CR right before the LF is part of the line break, as a CRLF checkout of a committed hook script
    /// gives it (owner decision 2026-12-18). Such a line at the end with no line break takes the LF before it, which
    /// <see cref="Insert"/> added. A line that differs in any other byte (indentation, a CR elsewhere, other text) stays.
    /// </summary>
    public static string RemoveExactLines(string text, string line) =>
        RemoveLinesWhere(text, (content, hasLineBreak) => IsExactLine(content, hasLineBreak, line), crlfBeforeLast: false);

    /// <summary>
    /// <paramref name="text"/> with every line that is exactly <paramref name="line"/> followed by CRLF ending in LF
    /// instead, so it compares with what <see cref="Insert"/> writes (<c>tenet doctor</c>, SPEC.md §7.11, §7.14). Every
    /// other byte is kept.
    /// </summary>
    public static string WithLfAfterExactLines(string text, string line)
    {
        var result = new System.Text.StringBuilder(text.Length);
        for (var start = 0; start < text.Length;)
        {
            var lineBreak = text.IndexOf('\n', start);
            var end = lineBreak < 0 ? text.Length : lineBreak + 1;
            var content = text[start..(lineBreak < 0 ? text.Length : lineBreak)];
            if (IsExactLine(content, lineBreak >= 0, line))
            {
                result.Append(line).Append('\n');
            }
            else
            {
                result.Append(text, start, end - start);
            }

            start = end;
        }

        return result.ToString();
    }

    /// <summary>
    /// Removes every line that ends with Tenet's marker, with its line break; a marked last line with no line break takes
    /// the line break before it (CRLF when the text has one there). The inverse of what <see cref="YamlInsertions"/> adds.
    /// </summary>
    public static string RemoveMarkedLines(string text) =>
        RemoveLinesWhere(text, (content, _) => IsMarked(content.TrimEnd('\r')), crlfBeforeLast: true);

    private static bool IsMarked(string line) => line.EndsWith(" " + Core.Hooks.HookCommand.Marker, StringComparison.Ordinal);

    // The text of one line without its LF is exactly the line, or the line plus the CR of a CRLF line break.
    private static bool IsExactLine(string content, bool hasLineBreak, string line) =>
        content == line || (hasLineBreak && content.Length == line.Length + 1 && content[^1] == '\r' && content.StartsWith(line, StringComparison.Ordinal));

    private static string RemoveLinesWhere(string text, Func<string, bool, bool> remove, bool crlfBeforeLast)
    {
        var kept = new System.Text.StringBuilder(text.Length);
        for (var start = 0; start < text.Length;)
        {
            var lineBreak = text.IndexOf('\n', start);
            var end = lineBreak < 0 ? text.Length : lineBreak + 1;
            if (!remove(text[start..(lineBreak < 0 ? text.Length : lineBreak)], lineBreak >= 0))
            {
                kept.Append(text, start, end - start);
            }
            else if (lineBreak < 0 && kept.Length > 0 && kept[^1] == '\n')
            {
                kept.Length -= crlfBeforeLast && kept.Length > 1 && kept[^2] == '\r' ? 2 : 1;
            }

            start = end;
        }

        return kept.ToString();
    }

    // husky 8's loader sources its own runner in the generated folder: `. "$(dirname -- "$0")/_/husky.sh"` and similar.
    // Only a line that sources a path ending in `/_/husky.sh` (quoted or not) counts; any other sourced script does not.
    private static bool IsHuskyLoaderLine(string trimmed)
    {
        if (!trimmed.StartsWith(". ", StringComparison.Ordinal))
        {
            return false;
        }

        var sourced = trimmed[2..].Trim();
        if (sourced.Length >= 2 && sourced[^1] is '"' or '\'' && sourced[0] == sourced[^1])
        {
            sourced = sourced[1..^1];
        }

        return sourced.EndsWith("/_/husky.sh", StringComparison.Ordinal);
    }

    private static int ContentStart(string text) => text.Length > 0 && text[0] == ByteOrderMark ? 1 : 0;
}
