namespace Tenet.Agent.Corrections;

/// <summary>
/// The cut of the AI edit sent to C1 (SPEC.md §9 C1 row; DECISIONS P2-14, P2-30 (b)): the first
/// <c>learning.max_correction_lines</c> lines, then at most 4,000 characters, never splitting a surrogate pair.
/// </summary>
internal static class C1InputCut
{
    /// <summary>The most characters sent.</summary>
    public const int MaxCharacters = 4_000;

    /// <summary><paramref name="text"/> (LF line endings) cut to <paramref name="maxLines"/> lines and 4,000 characters.</summary>
    public static string Cut(string text, int maxLines)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.Split('\n');
        var count = text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
        var cut = count > maxLines ? string.Join('\n', lines.Take(maxLines)) : text;
        if (cut.Length <= MaxCharacters)
        {
            return cut;
        }

        var length = char.IsHighSurrogate(cut[MaxCharacters - 1]) ? MaxCharacters - 1 : MaxCharacters;
        return cut[..length];
    }
}
