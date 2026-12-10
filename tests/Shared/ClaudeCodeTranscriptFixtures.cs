using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tenet.Tests.Shared;

/// <summary>
/// The Claude Code transcripts in <c>tests/fixtures/claude-code/</c>, recorded on Windows under <c>C:\work\demo</c>.
/// A test moves them into its own repository: every recorded path under that root gets the test's root and this
/// system's directory separator, so a path the AI edited is inside the repository on every OS.
/// </summary>
internal static partial class ClaudeCodeTranscriptFixtures
{
    /// <summary>The text of the fixture <paramref name="name"/>, with its recorded paths moved under <paramref name="root"/>.</summary>
    public static string ReadMovedTo(string name, string root)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "claude-code", name));
        var escapedRoot = Escape(root);
        var escapedSeparator = Escape(Path.DirectorySeparatorChar.ToString());
        return RecordedPath().Replace(
            text,
            match => escapedRoot + match.Groups["rest"].Value.Replace(@"\\", escapedSeparator, StringComparison.Ordinal));
    }

    private static string Escape(string value) =>
        JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();

    // The recorded root as it is written in JSON ("C:\\work\\demo"), then each "\\<segment>" below it.
    [GeneratedRegex(@"C:\\\\work\\\\demo(?<rest>(?:\\\\[^""\\\s]+)*)")]
    private static partial Regex RecordedPath();
}
