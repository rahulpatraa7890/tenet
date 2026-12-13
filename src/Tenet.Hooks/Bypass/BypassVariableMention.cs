using System.Text;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds <c>TENET_BYPASS</c> in a shell command line (SPEC.md §7.16, DECISIONS W4-d): the agent may not set the
/// developer's escape hatch itself. The rule is simple and denies an ambiguous shape: the text, with quotes
/// (<c>'</c>, <c>"</c>), backslashes, PowerShell backticks and escaped line ends removed, contains the name in any letter
/// case. So a command that only reads or searches for the name is found too; a name built at run time is not. The text
/// is only read (R-SEC-9).
/// </summary>
internal static class BypassVariableMention
{
    private const string Name = "TENET_BYPASS";

    /// <summary>True when <paramref name="commandLine"/> mentions <c>TENET_BYPASS</c>.</summary>
    public static bool IsIn(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        return Unescaped(commandLine).Contains(Name, StringComparison.OrdinalIgnoreCase);
    }

    // The text without what a shell removes or joins over: an escaped line end (a backslash or backtick before a line
    // end) is dropped whole, then every quote, backslash and backtick.
    private static string Unescaped(string text)
    {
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
            }
            else if (c is not ('\'' or '"'))
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }
}
