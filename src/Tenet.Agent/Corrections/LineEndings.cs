namespace Tenet.Agent.Corrections;

/// <summary>Line-ending normalisation for silent corrections (SPEC.md §7.2 "Line endings"; DECISIONS P2-7).</summary>
internal static class LineEndings
{
    /// <summary>Returns <paramref name="text"/> with every CRLF and every lone CR turned into LF.</summary>
    public static string ToLf(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
}
