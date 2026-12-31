using System.Text;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// bash's <c>$'…'</c> quoting (SPEC.md §7.16, DECISIONS T4.7-7), decoded as far as finding commands needs: <c>\'</c>,
/// <c>\"</c>, <c>\\</c> and <c>\?</c> are the character itself, and <c>\n</c>, <c>\r</c> and <c>\t</c> a line end, a return
/// and a tab; any other escape, also one that names a character by its code, stays as it is written.
/// </summary>
internal static class AnsiCQuotedText
{
    /// <summary>
    /// The text of the quoting whose <c>$</c> stands at <paramref name="at"/>, which is moved behind the end quote: the
    /// next <c>'</c> without a backslash before it, or the end of <paramref name="text"/>.
    /// </summary>
    public static string Read(string text, ref int at)
    {
        var decoded = new StringBuilder();
        for (at += 2; at < text.Length && text[at] != '\''; at++)
        {
            if (text[at] == '\\' && at + 1 < text.Length)
            {
                at++;
                decoded.Append(Decoded(text[at]));
            }
            else
            {
                decoded.Append(text[at]);
            }
        }

        at++;
        return decoded.ToString();
    }

    private static string Decoded(char escaped) => escaped switch
    {
        '\'' or '"' or '\\' or '?' => escaped.ToString(),
        'n' => "\n",
        'r' => "\r",
        't' => "\t",
        _ => "\\" + escaped,
    };
}
