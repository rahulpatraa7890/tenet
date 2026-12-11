using Tenet.Agent.Corrections;

namespace Tenet.Agent.Llm;

/// <summary>
/// The input cut of C1 and C2 (SPEC.md §9; DECISIONS P2-14, P2-31): the first <c>learning.max_correction_lines</c>
/// lines of a text, then its first 4,000 characters (the snippet cap of SPEC.md §7.17). CRLF and a lone CR become LF
/// first, so lines are counted and returned alike for every line ending; a surrogate pair is never split.
/// </summary>
public static class SnippetCut
{
    /// <summary>The most characters a cut text keeps.</summary>
    public const int MaxCharacters = 4000;

    /// <summary><paramref name="text"/> cut to its first <paramref name="maxLines"/> lines and <see cref="MaxCharacters"/> characters.</summary>
    public static string Cut(string text, int maxLines)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLines, 1);
        text = LineEndings.ToLf(text);

        var end = 0;
        for (var line = 0; line < maxLines; line++)
        {
            var newline = text.IndexOf('\n', end);
            if (newline < 0)
            {
                end = text.Length;
                break;
            }

            // A text of exactly maxLines lines keeps its final line break; a longer one is cut before the break.
            end = line == maxLines - 1 && newline < text.Length - 1 ? newline : newline + 1;
        }

        if (end > MaxCharacters)
        {
            end = char.IsHighSurrogate(text[MaxCharacters - 1]) ? MaxCharacters - 1 : MaxCharacters;
        }

        return text[..end];
    }
}
