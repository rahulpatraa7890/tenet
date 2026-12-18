using System.Globalization;
using System.Text;

namespace Tenet.Core.Text;

/// <summary>
/// Makes text safe to print on a terminal. A message can carry text from the repository (a path, a git error), and a
/// control character in it could move the cursor, recolour the screen or start a forged line of output; an invisible
/// format character (a bidi override, a zero-width character) could reorder or hide text, and the line and paragraph
/// separators could break a line. So every C0 and C1 control character and DEL is printed as <c>\xHH</c>, and every
/// format character (Unicode category Cf) and U+2028 / U+2029 as <c>\u{XXXX}</c> (T1.16 security review).
/// </summary>
public static class TerminalText
{
    /// <summary><paramref name="text"/> with each such character written as a visible escape; the same string when it has none.</summary>
    public static string Escape(string text)
    {
        if (!text.EnumerateRunes().Any(NeedsEscape))
        {
            return text;
        }

        var escaped = new StringBuilder(text.Length + 16);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsControl(rune))
            {
                escaped.Append(CultureInfo.InvariantCulture, $"\\x{rune.Value:X2}");
            }
            else if (NeedsEscape(rune))
            {
                escaped.Append(CultureInfo.InvariantCulture, $"\\u{{{rune.Value:X4}}}");
            }
            else
            {
                escaped.Append(rune.ToString());
            }
        }

        return escaped.ToString();
    }

    private static bool NeedsEscape(Rune rune) =>
        Rune.IsControl(rune)
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
