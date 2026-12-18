using System.Globalization;
using Tenet.Core.Text;
using Tenet.Profiles.Reports;

namespace Tenet.Cli.Profiles;

/// <summary>
/// The text <c>tenet profiles</c> prints (SPEC.md §7.9 Details; DECISIONS W4-f T5.2-4, T5.2-5, T5.2-6, T5.2-9): the
/// header with the window, then per model a line with its name and its rows indented by 2 spaces, one blank line between
/// blocks; or the no-data sentence. Names come from the database, so every one is escaped as in <c>doctor</c> (§7.14).
/// </summary>
internal static class ProfilesText
{
    /// <summary>The lines for <paramref name="report"/>; <paramref name="model"/> is the <c>--model</c> value, null when not given.</summary>
    public static IReadOnlyList<string> Lines(ModelProfileReport report, string? model)
    {
        if (report.Models.Count == 0)
        {
            return [model is null ? "tenet: no profile data." : $"tenet: no profile data for model {TerminalText.Escape(model)}."];
        }

        var lines = new List<string> { string.Create(CultureInfo.InvariantCulture, $"tenet: model profiles over the last {report.WindowDays} days.") };
        foreach (var block in report.Models)
        {
            if (lines.Count > 1)
            {
                lines.Add(string.Empty);
            }

            lines.Add(TerminalText.Escape(block.Model));
            lines.AddRange(block.Rules.Select(rule => string.Create(
                CultureInfo.InvariantCulture,
                $"  {TerminalText.Escape(rule.RuleId)}  breaks {rule.Breaks}  fixes {rule.Fixes}  last {rule.LastSeen.UtcDateTime:yyyy-MM-dd}")));
        }

        return lines;
    }
}
