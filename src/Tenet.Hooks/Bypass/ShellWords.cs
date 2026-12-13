using System.Text;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Reads shell text the way a POSIX shell or bash splits it into words, closely enough to find the programs a command
/// line starts and their arguments; it never runs, expands or rewrites anything (R-SEC-9). The text comes from the
/// model, so nothing about it is trusted: unterminated quotes and a trailing backslash are read to the end, and the
/// reader never fails. Words are handed out one at a time, so memory stays bounded by the longest word.
/// </summary>
internal static class ShellWords
{
    // How often the reader looks at the cancellation token: the hook budget stops a very long text (SPEC.md §3.3).
    private const int CancellationCheckInterval = 4096;

    /// <summary>
    /// The words of <paramref name="text"/> with the shell's quoting removed, and <see langword="null"/> after each
    /// simple command: at a line end, <c>;</c>, <c>&amp;</c>, <c>|</c>, <c>(</c>, <c>)</c> and a backquote, and at the end
    /// of the text. A <c>#</c> that starts a word starts a comment that runs to the end of the line.
    /// </summary>
    public static IEnumerable<string?> Read(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        var word = new StringBuilder();
        var inWord = false;
        var i = 0;
        var steps = 0;
        while (i < text.Length)
        {
            if (++steps % CancellationCheckInterval == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var c = text[i];
            if (c == '\\')
            {
                i = Escaped(text, i, word, ref inWord);
            }
            else if (c == '\'')
            {
                i = SingleQuoted(text, i, word);
                inWord = true;
            }
            else if (c == '"')
            {
                i = DoubleQuoted(text, i, word);
                inWord = true;
            }
            else if (c is ' ' or '\t' or '\r')
            {
                if (inWord)
                {
                    yield return Take(word, ref inWord);
                }

                i++;
            }
            else if (c == '#' && !inWord)
            {
                var lineEnd = text.IndexOf('\n', i);
                i = lineEnd < 0 ? text.Length : lineEnd;
            }
            else if (EndsCommand(c) && !IsRedirection(c, word, inWord))
            {
                if (inWord)
                {
                    yield return Take(word, ref inWord);
                }

                yield return null;
                i++;
            }
            else
            {
                word.Append(c);
                inWord = true;
                i++;
            }
        }

        if (inWord)
        {
            yield return Take(word, ref inWord);
        }

        yield return null;
    }

    private static bool EndsCommand(char c) => c is '\n' or ';' or '&' or '|' or '(' or ')' or '`';

    // `2>&1`, `>&2` and `>|` are redirections inside one word, not a command list or a pipe.
    private static bool IsRedirection(char c, StringBuilder word, bool inWord) =>
        c is '&' or '|' && inWord && word.Length > 0 && word[^1] is '>' or '<';

    // A backslash outside quotes keeps the next character as it is; before a line end it joins the two lines.
    private static int Escaped(string text, int i, StringBuilder word, ref bool inWord)
    {
        if (i + 1 >= text.Length)
        {
            return i + 1;
        }

        if (text[i + 1] == '\n')
        {
            return i + 2;
        }

        if (text[i + 1] == '\r' && i + 2 < text.Length && text[i + 2] == '\n')
        {
            return i + 3;
        }

        word.Append(text[i + 1]);
        inWord = true;
        return i + 2;
    }

    // Inside single quotes every character is itself, up to the next single quote.
    private static int SingleQuoted(string text, int i, StringBuilder word)
    {
        var close = text.IndexOf('\'', i + 1);
        var end = close < 0 ? text.Length : close;
        word.Append(text, i + 1, end - i - 1);
        return end + 1;
    }

    // Inside double quotes a backslash only escapes $, `, ", \ and a line end (which it removes).
    private static int DoubleQuoted(string text, int i, StringBuilder word)
    {
        i++;
        while (i < text.Length && text[i] != '"')
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] is '$' or '`' or '"' or '\\' or '\n')
            {
                if (text[i + 1] != '\n')
                {
                    word.Append(text[i + 1]);
                }

                i += 2;
            }
            else
            {
                word.Append(text[i]);
                i++;
            }
        }

        return i + 1;
    }

    private static string Take(StringBuilder word, ref bool inWord)
    {
        var taken = word.ToString();
        word.Clear();
        inWord = false;
        return taken;
    }
}
