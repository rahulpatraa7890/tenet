using System.Globalization;
using System.Text;

namespace Tenet.Agent.Llm;

/// <summary>
/// Finds the tag-like sequences of the data delimiter <c>data</c> and escapes their less-than sign (R-SEC-8; DECISIONS
/// P2-17, P2-27). A sequence is a less-than sign (<c>&lt;</c>, or its fullwidth or small form U+FF1C, U+FE64), optional
/// spaces, an optional slash (<c>/</c> or fullwidth U+FF0F), optional spaces, then a whole word that folds to
/// <c>data</c>. Format characters (category Cf, such as zero-width spaces) count as spaces and are skipped inside the
/// word. The word is folded by NFKC, then by a fixed map that works without ICU (fullwidth letters and digits, lower
/// case, and the Cyrillic and Greek letters that look like <c>a</c>, <c>d</c> and <c>t</c>). Only the less-than sign
/// changes, to <c>&amp;lt;</c>; everything else is kept, so code such as <c>List&lt;int&gt;</c> is unchanged.
/// Deterministic (R-CODE-12).
/// </summary>
internal static class DelimiterEscaper
{
    private const string Delimiter = "data";
    private const string EscapedLessThan = "&lt;";

    // A word longer than this cannot fold to "data"; reading stops there.
    private const int MaxWordLength = 32;

    /// <summary><paramref name="data"/> with every delimiter-like less-than sign written as <c>&amp;lt;</c>.</summary>
    public static string Escape(string data)
    {
        ArgumentNullException.ThrowIfNull(data);

        StringBuilder? text = null;
        var copied = 0;
        for (var index = 0; index < data.Length; index++)
        {
            if (IsLessThan(data[index]) && StartsDelimiter(data, index + 1))
            {
                text ??= new StringBuilder(data.Length + EscapedLessThan.Length);
                text.Append(data, copied, index - copied).Append(EscapedLessThan);
                copied = index + 1;
            }
        }

        return text is null ? data : text.Append(data, copied, data.Length - copied).ToString();
    }

    private static bool IsLessThan(char value) => value is '<' or '\uFF1C' or '\uFE64';

    private static bool IsSlash(char value) => value is '/' or '\uFF0F';

    private static bool StartsDelimiter(string data, int start)
    {
        var index = SkipSpaces(data, start);
        if (index < data.Length && IsSlash(data[index]))
        {
            index = SkipSpaces(data, index + 1);
        }

        var word = new StringBuilder();
        while (index < data.Length && Rune.TryGetRuneAt(data, index, out var rune))
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category != UnicodeCategory.Format)
            {
                if (!IsWordCategory(category))
                {
                    break;
                }

                if (word.Length >= MaxWordLength)
                {
                    return false;
                }

                word.Append(rune.ToString());
            }

            index += rune.Utf16SequenceLength;
        }

        return word.Length > 0 && string.Equals(Fold(word.ToString()), Delimiter, StringComparison.Ordinal);
    }

    private static int SkipSpaces(string data, int index)
    {
        while (index < data.Length && (char.IsWhiteSpace(data[index]) || char.GetUnicodeCategory(data[index]) == UnicodeCategory.Format))
        {
            index++;
        }

        return index;
    }

    // The characters a regular expression's \w matches: letters, digits, marks and connector punctuation such as '_'.
    private static bool IsWordCategory(UnicodeCategory category) => category is
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
        or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.DecimalDigitNumber
        or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber or UnicodeCategory.NonSpacingMark
        or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.ConnectorPunctuation;

    private static string Fold(string word) => FoldWithoutNormalization(word.Normalize(NormalizationForm.FormKC));

    /// <summary>
    /// The fixed part of the fold, which needs no ICU: fullwidth Latin letters and digits (U+FF21–FF3A, U+FF41–FF5A,
    /// U+FF10–FF19) to ASCII, lower case, then the Cyrillic and Greek look-alikes of <c>a</c>, <c>d</c> and <c>t</c>. With
    /// invariant globalization (no ICU) the NFKC step changes nothing, so this map alone must catch <c>ｄａｔａ</c>.
    /// </summary>
    internal static string FoldWithoutNormalization(string word)
    {
        var folded = word.ToCharArray();
        for (var index = 0; index < folded.Length; index++)
        {
            folded[index] = folded[index] switch
            {
                >= 'Ａ' and <= 'Ｚ' and var upper => (char)('A' + (upper - 'Ａ')),
                >= 'ａ' and <= 'ｚ' and var lower => (char)('a' + (lower - 'ａ')),
                >= '０' and <= '９' and var digit => (char)('0' + (digit - '０')),
                var other => other,
            };
        }

        folded = new string(folded).ToLowerInvariant().ToCharArray();
        for (var index = 0; index < folded.Length; index++)
        {
            folded[index] = folded[index] switch
            {
                'а' or 'α' => 'a', // Cyrillic a, Greek alpha
                'ԁ' => 'd', // Cyrillic komi de
                'т' or 'τ' => 't', // Cyrillic te, Greek tau
                var other => other,
            };
        }

        return new string(folded);
    }
}
