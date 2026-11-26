namespace Tenet.Cli.Init;

/// <summary>
/// Adds whole lines that end with Tenet's marker to a text file and never changes a byte that was there (SPEC.md
/// §7.11). Removing every marked line, with its line break, gives the original text back, and a marked last line with
/// no line break takes the one before it; that is how <c>tenet uninstall</c> restores a file byte for byte (§7.15).
/// </summary>
internal static class MarkedLines
{
    private static readonly string[] PosixShells = ["sh", "bash", "dash", "zsh", "ksh", "ash"];

    /// <summary>
    /// Inserts <paramref name="line"/> into a hook script right after its <c>#!</c> line, or at the top when it has none
    /// (SPEC.md §7.11): a shell script exits with its last command's status, so an appended line could switch a failing
    /// hook off, and a script ending in <c>exit</c> or <c>exec</c> would never reach it.
    /// </summary>
    public static string InsertAfterInterpreterLine(string script, string line)
    {
        if (!script.StartsWith("#!", StringComparison.Ordinal))
        {
            return Insert(script, 0, [line], "\n");
        }

        var lineBreak = script.IndexOf('\n', StringComparison.Ordinal);
        return Insert(script, lineBreak < 0 ? script.Length : lineBreak + 1, [line], "\n");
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
    /// True when a shell line can be inserted safely: the script names a POSIX shell on its <c>#!</c> line, or has no such
    /// line (git and husky then run it with sh).
    /// </summary>
    public static bool IsShellScript(string text)
    {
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
}
