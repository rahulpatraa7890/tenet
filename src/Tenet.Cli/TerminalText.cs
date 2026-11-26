using System.Globalization;
using System.Text;

namespace Tenet.Cli;

/// <summary>
/// Makes text safe to print on a terminal. A message can carry text from the repository (a path, a git error), and a
/// control character in it could move the cursor, recolour the screen or start a forged line of output, so every C0
/// and C1 control character and DEL is printed as a visible escape such as <c>\x1B</c> (T1.16 security review).
/// </summary>
internal static class TerminalText
{
    /// <summary><paramref name="text"/> with each control character written as <c>\xHH</c>; the same string when it has none.</summary>
    public static string Escape(string text)
    {
        if (!text.Any(char.IsControl))
        {
            return text;
        }

        var escaped = new StringBuilder(text.Length + 16);
        foreach (var character in text)
        {
            if (char.IsControl(character))
            {
                escaped.Append(CultureInfo.InvariantCulture, $"\\x{(int)character:X2}");
            }
            else
            {
                escaped.Append(character);
            }
        }

        return escaped.ToString();
    }
}
