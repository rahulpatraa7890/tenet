namespace Tenet.Cli.Init;

/// <summary>Line positions in a text file that Tenet adds lines to.</summary>
internal static class TextLines
{
    /// <summary>The line break the file uses: CRLF when it has one, else LF.</summary>
    public static string LineBreakOf(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>
    /// The start of the line after the content that ends at <paramref name="contentEnd"/>, or the end of the text. A
    /// position already at the start of a line (or in its indentation) is that line's start.
    /// </summary>
    public static int NextLineStart(string text, int contentEnd)
    {
        var index = contentEnd;
        while (index > 0 && text[index - 1] is ' ' or '\t')
        {
            index--;
        }

        if (index == 0 || text[index - 1] == '\n')
        {
            return index;
        }

        var lineBreak = text.IndexOf('\n', contentEnd);
        return lineBreak < 0 ? text.Length : lineBreak + 1;
    }

    /// <summary>The column of <paramref name="index"/>: how many characters come before it on its line.</summary>
    public static int ColumnOf(string text, int index) => index - (index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1);

    /// <summary>The text from the start of the line of <paramref name="index"/> up to it.</summary>
    public static string LinePrefix(string text, int index) => text.Substring(index - ColumnOf(text, index), ColumnOf(text, index));

    /// <summary><paramref name="count"/> spaces.</summary>
    public static string Spaces(int count) => new(' ', count);
}
