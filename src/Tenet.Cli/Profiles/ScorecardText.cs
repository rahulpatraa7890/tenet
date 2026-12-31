using System.Globalization;
using Tenet.Core.Profiles;
using Tenet.Core.Text;

namespace Tenet.Cli.Profiles;

/// <summary>
/// The text of <c>tenet profiles --scorecard</c> (SPEC.md §7.21 Details; DECISIONS W4-f T5.6-1): the header, the rows of
/// all rules, a block per rule, the comparisons with the line on what can distort them, and the fixed line that there
/// is no overall ranking; or the no-data sentence. Every name is escaped as in <c>doctor</c> (§7.14).
/// </summary>
internal static class ScorecardText
{
    /// <summary>The lines for <paramref name="scorecard"/>.</summary>
    public static IReadOnlyList<string> Lines(Scorecard scorecard)
    {
        ArgumentNullException.ThrowIfNull(scorecard);
        if (scorecard.Models.Count == 0)
        {
            return ["tenet: no scorecard data."];
        }

        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"tenet: model scorecard over the last {scorecard.WindowDays} days, breaks per 100 AI edits."),
            "all rules",
        };
        lines.AddRange(scorecard.Models.Select(Row));
        foreach (var rule in scorecard.Rules)
        {
            lines.Add(string.Empty);
            lines.Add("rule " + TerminalText.Escape(rule.RuleId));
            lines.AddRange(rule.Models.Select(Row));
        }

        if (scorecard.Comparisons.Count > 0)
        {
            lines.Add(string.Empty);
            lines.AddRange(scorecard.Comparisons.Select(Sentence));
            lines.Add(
                "Compared only on AI edits that a warn or block rule covers; rules added or changed in this time, different kinds of files and sub-agent edits can distort this.");
        }

        lines.Add(string.Empty);
        lines.Add("Models are often used for different tasks, so no overall ranking is given.");
        return lines;
    }

    private static string Row(ScorecardRow row)
    {
        var counts = string.Create(CultureInfo.InvariantCulture, $"  {TerminalText.Escape(row.Model)}  edits {row.Edits}  breaks {row.Breaks}  ");
        return counts + (row.Rate is { } rate
            ? string.Create(CultureInfo.InvariantCulture, $"rate {rate.Per100:F2}  95 % interval {rate.Low:F2} to {rate.High:F2}")
            : "not enough data");
    }

    private static string Sentence(ScorecardComparison comparison)
    {
        var first = TerminalText.Escape(comparison.First);
        var second = TerminalText.Escape(comparison.Second);
        return comparison.IsClear
            ? $"fewer breaks recorded per 100 AI edits for {first} than for {second} (intervals do not overlap)"
            : $"difference between {first} and {second} is not clear";
    }
}
