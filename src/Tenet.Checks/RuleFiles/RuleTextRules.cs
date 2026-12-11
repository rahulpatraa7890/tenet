using System.Globalization;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The rules for the text fields of a rule file (SPEC.md §5.3; DECISIONS P3-1 g, p). Text reaches AGENTS.md, the pre-edit
/// note and the model's failure message, so it is plain: a one-line field has no control character and no Unicode line
/// separator; a longer field may also hold line feeds and tabs. No text holds a format character (bidi overrides,
/// zero-width characters), a lone surrogate or a private-use character, which could hide text from a reviewer or the
/// model. Lengths count UTF-16 code units. Each check returns the problem, phrased to follow the field's name, or null.
/// </summary>
internal static class RuleTextRules
{
    private const string Hidden =
        "must not hold a bidi override, zero-width or other format character, a lone surrogate or a private-use character.";

    public static Func<string, string?> OneLine(int max) => text =>
        text.Length == 0 || text.Length > max ? $"must be 1 to {max} characters."
        : text.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029')
            ? "must be one line of plain text: no line break, tab or other control character."
        : HasHiddenCharacter(text) ? Hidden
        : null;

    public static Func<string, string?> LongText(int max) => text =>
        text.Length == 0 || text.Length > max ? $"must be 1 to {max} characters."
        : text.Any(character => char.IsControl(character) && character is not ('\n' or '\t'))
            ? "must be plain text: line feeds and tabs are allowed, other control characters are not."
        : HasHiddenCharacter(text) ? Hidden
        : null;

    // A surrogate is checked as a pair: a valid pair is one character outside the basic plane, a lone one is refused.
    private static bool HasHiddenCharacter(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsSurrogate(text[index]))
            {
                if (!char.IsSurrogatePair(text, index))
                {
                    return true;
                }

                if (CharUnicodeInfo.GetUnicodeCategory(char.ConvertToUtf32(text, index)) is UnicodeCategory.Format or UnicodeCategory.PrivateUse)
                {
                    return true;
                }

                index++;
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(text[index]) is UnicodeCategory.Format or UnicodeCategory.PrivateUse)
            {
                return true;
            }
        }

        return false;
    }
}
