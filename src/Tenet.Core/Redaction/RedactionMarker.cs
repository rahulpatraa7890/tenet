using System.Text.RegularExpressions;

namespace Tenet.Core.Redaction;

/// <summary>The <c>[REDACTED:&lt;kind&gt;]</c> marker that replaces a secret (SPEC.md §8).</summary>
internal static partial class RedactionMarker
{
    /// <summary>Regex text for one whole marker, used by the patterns to skip a value that is exactly a marker.</summary>
    public const string Pattern = @"\[REDACTED:[a-z-]+\]";

    /// <summary>The marker for <paramref name="kind"/>.</summary>
    public static string For(string kind) => $"[REDACTED:{kind}]";

    /// <summary>The position and length of every marker in <paramref name="text"/>.</summary>
    public static IReadOnlyList<(int Start, int Length)> Find(string text)
    {
        var spans = new List<(int Start, int Length)>();
        foreach (var match in Marker().EnumerateMatches(text))
        {
            spans.Add((match.Index, match.Length));
        }

        return spans;
    }

    /// <summary>True when the range lies wholly inside one of <paramref name="spans"/>, which are sorted by start.</summary>
    public static bool IsInside(IReadOnlyList<(int Start, int Length)> spans, int index, int length)
    {
        // Binary search for the last span starting at or before index: text built to produce thousands of markers
        // must not make every later match scan all of them.
        int low = 0, high = spans.Count - 1, candidate = -1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (spans[middle].Start <= index)
            {
                candidate = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return candidate >= 0 && index + length <= spans[candidate].Start + spans[candidate].Length;
    }

    [GeneratedRegex(Pattern)]
    private static partial Regex Marker();
}
