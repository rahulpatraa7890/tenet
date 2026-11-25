using System.Globalization;
using System.Text.RegularExpressions;

namespace Tenet.Core.Config.Yaml;

/// <summary>
/// Decides whether one <c>redaction.extra_patterns</c> entry is safe to run. The patterns come from an untrusted
/// repository and run over every transcript, so each must run in linear time (non-backtracking mode: no
/// backreferences or lookarounds), stay small, and never match zero characters, which would put a redaction marker
/// between every pair of characters.
/// </summary>
internal static partial class ExtraPatternCheck
{
    // Text on which a zero-width pattern (\b, ^, x?, (?m)$ ...) shows itself.
    private static readonly string[] Samples = ["", "a b", "ab, cd\n12 "];

    public static bool IsSafe(string? pattern) =>
        !string.IsNullOrEmpty(pattern)
        && pattern.Length <= ConfigLimits.MaxExtraPatternLength
        && RepetitionTotal(pattern) <= ConfigLimits.MaxPatternRepetitions
        && CompilesWithoutZeroWidthMatches(pattern);

    // Counted repetitions ({n}, {n,}, {n,m}) are expanded by the engine, and nested ones multiply; their larger
    // numbers, added up over the whole pattern, are held to the cap. Escaped braces count too, which only errs on
    // the side of refusing.
    private static long RepetitionTotal(string pattern)
    {
        long total = 0;
        foreach (Match repetition in CountedRepetition().Matches(pattern))
        {
            var largest = Math.Max(Number(repetition.Groups["min"].Value), Number(repetition.Groups["max"].Value));
            total = Math.Min(total + largest, long.MaxValue / 2);
        }

        return total;
    }

    // Longer than 9 digits is far past every cap; treating it as huge avoids overflow.
    private static long Number(string digits) =>
        digits.Length == 0 ? 0 : digits.Length > 9 ? long.MaxValue / 2 : long.Parse(digits, CultureInfo.InvariantCulture);

    private static bool CompilesWithoutZeroWidthMatches(string pattern)
    {
        try
        {
            var regex = new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
            foreach (var sample in Samples)
            {
                foreach (var match in regex.EnumerateMatches(sample))
                {
                    if (match.Length == 0)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"\{(?<min>\d+)(?:,(?<max>\d*))?\}", RegexOptions.CultureInvariant)]
    private static partial Regex CountedRepetition();
}
