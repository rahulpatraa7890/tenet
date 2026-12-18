using System.Text;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// The whole-text reading of a shell command line that the bypass guard's simple matches use (SPEC.md §7.16, DECISIONS
/// W4-d): the text without what a shell removes or joins over, and whole words in it. Nothing is run or expanded
/// (R-SEC-9).
/// </summary>
internal static class ShellText
{
    /// <summary>
    /// The text without escaped line ends (a backslash or backtick before a line end, dropped whole), then without every
    /// quote and backtick, and without every backslash unless <paramref name="keepBackslashes"/> (a Windows path).
    /// </summary>
    public static string Unescaped(string text, bool keepBackslashes = false)
    {
        ArgumentNullException.ThrowIfNull(text);

        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\\' or '`')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
                else if (i + 2 < text.Length && text[i + 1] == '\r' && text[i + 2] == '\n')
                {
                    i += 2;
                }
                else if (c == '\\' && keepBackslashes)
                {
                    result.Append(c);
                }
            }
            else if (c is not ('\'' or '"'))
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// The places where <paramref name="word"/> stands in <paramref name="text"/> as a whole word, in any letter case: the
    /// character before it is not a letter, digit, <c>_</c>, <c>-</c> or <c>.</c>, and the one after it is not a letter,
    /// digit, <c>_</c> or <c>-</c>. Each place is the index just after the word.
    /// </summary>
    public static IEnumerable<int> WholeWordEnds(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
             at >= 0;
             at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + word.Length;
            if ((at == 0 || !(IsWordCharacter(text[at - 1]) || text[at - 1] == '.')) && !IsWordCharacterAt(text, end))
            {
                yield return end;
            }
        }
    }

    /// <summary>True when <paramref name="text"/> at <paramref name="index"/> starts the whole word <paramref name="word"/>.</summary>
    public static bool IsWholeWordAt(string text, int index, string word) =>
        index + word.Length <= text.Length
        && text.AsSpan(index, word.Length).Equals(word, StringComparison.OrdinalIgnoreCase)
        && !IsWordCharacterAt(text, index + word.Length);

    /// <summary>The index of the first character at or after <paramref name="index"/> that is not a space or tab.</summary>
    public static int SkipSpaces(string text, int index)
    {
        while (index < text.Length && text[index] is ' ' or '\t')
        {
            index++;
        }

        return index;
    }

    private static bool IsWordCharacterAt(string text, int index) => index < text.Length && IsWordCharacter(text[index]);

    private static bool IsWordCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-';
}
