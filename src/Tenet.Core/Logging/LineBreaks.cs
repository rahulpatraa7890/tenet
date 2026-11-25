namespace Tenet.Core.Logging;

/// <summary>Escapes carriage returns and line feeds, so one message stays on one log line (SPEC.md §5.9).</summary>
internal static class LineBreaks
{
    public static string Escape(string text) =>
        text.Replace("\r", @"\r", StringComparison.Ordinal).Replace("\n", @"\n", StringComparison.Ordinal);
}
