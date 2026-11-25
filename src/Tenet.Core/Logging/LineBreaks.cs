namespace Tenet.Core.Logging;

/// <summary>
/// Escapes every line separator (CR, LF, NEL, LINE SEPARATOR, PARAGRAPH SEPARATOR), so one message stays on one log
/// line whatever a viewer treats as a line end (SPEC.md §5.9).
/// </summary>
internal static class LineBreaks
{
    public static string Escape(string text) =>
        text.Replace("\r", @"\r", StringComparison.Ordinal)
            .Replace("\n", @"\n", StringComparison.Ordinal)
            .Replace("\u0085", @"\u0085", StringComparison.Ordinal)
            .Replace("\u2028", @"\u2028", StringComparison.Ordinal)
            .Replace("\u2029", @"\u2029", StringComparison.Ordinal);
}
