namespace Tenet.Checks.HitFilters;

/// <summary>
/// Reads a <c>tenet-ignore</c> comment line (SPEC.md §7.8 step 3; DECISIONS W4-b): after leading whitespace, one leader of
/// a fixed list, optional whitespace, <c>tenet-ignore:</c>, optional whitespace, one rule id up to the next whitespace, then
/// the reason, with surrounding whitespace and one trailing <c>*/</c> or <c>--&gt;</c> trimmed. A line that is anything
/// else is no suppression. The line is repository data: it is only compared, never run.
/// </summary>
internal static class SuppressionComment
{
    private const string Marker = "tenet-ignore:";

    // "<!--" before "--", so an HTML comment is read whole.
    private static readonly string[] Leaders = ["<!--", "//", "/*", "--", "#", ";"];

    private static readonly string[] Closers = ["*/", "-->"];

    /// <summary>
    /// True when <paramref name="line"/> is a <c>tenet-ignore</c> comment naming a rule; <paramref name="reason"/> is empty
    /// when it gives none.
    /// </summary>
    public static bool TryRead(string line, out string ruleId, out string reason)
    {
        ruleId = string.Empty;
        reason = string.Empty;
        var text = line.TrimStart();
        var leader = Array.Find(Leaders, l => text.StartsWith(l, StringComparison.Ordinal));
        if (leader is null)
        {
            return false;
        }

        text = text[leader.Length..].TrimStart();
        if (!text.StartsWith(Marker, StringComparison.Ordinal))
        {
            return false;
        }

        text = text[Marker.Length..].TrimStart();
        var idLength = 0;
        while (idLength < text.Length && !char.IsWhiteSpace(text[idLength]))
        {
            idLength++;
        }

        if (idLength == 0)
        {
            return false;
        }

        ruleId = text[..idLength];
        var rest = text[idLength..].Trim();
        var closer = Array.Find(Closers, c => rest.EndsWith(c, StringComparison.Ordinal));
        reason = closer is null ? rest : rest[..^closer.Length].Trim();
        return true;
    }
}
