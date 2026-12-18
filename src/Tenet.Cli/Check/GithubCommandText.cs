using Tenet.Core.Text;

namespace Tenet.Cli.Check;

/// <summary>
/// Escaping for GitHub Actions workflow commands (DECISIONS W4-d T4.5 (4), (9)): repository text is first escaped for the
/// terminal (R-SEC-9; line feeds kept in a message), then by GitHub's rules: in the message <c>%</c>, CR and LF become
/// <c>%25</c>, <c>%0D</c> and <c>%0A</c>; in a property also <c>:</c> and <c>,</c> become <c>%3A</c> and <c>%2C</c>. So no text
/// from the repository can end the command early or start another one.
/// </summary>
internal static class GithubCommandText
{
    /// <summary>A message (the part after <c>::</c>); its line feeds stay line breaks in the annotation.</summary>
    public static string Data(string text) =>
        string.Join("\n", text.Split('\n').Select(TerminalText.Escape))
            .Replace("%", "%25", StringComparison.Ordinal)
            .Replace("\r", "%0D", StringComparison.Ordinal)
            .Replace("\n", "%0A", StringComparison.Ordinal);

    /// <summary>A property value, such as <c>file=</c>.</summary>
    public static string Property(string text) =>
        Data(text).Replace(":", "%3A", StringComparison.Ordinal).Replace(",", "%2C", StringComparison.Ordinal);
}
