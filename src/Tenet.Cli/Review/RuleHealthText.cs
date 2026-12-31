using System.Globalization;
using Tenet.Agent.Review;
using Tenet.Core.Checks;
using Tenet.Core.Text;

namespace Tenet.Cli.Review;

/// <summary>
/// The text of the rule-health listing at the top of <c>tenet review</c> (SPEC.md §7.12 step 2; DECISIONS W4-f T4.10-4,
/// T4.10-5): each rule with its modes, its local demotion and its numbers, the false-alarm kinds kept apart, and how to
/// change the rule by hand. Every line is escaped as <c>doctor</c> does (§7.14, R-SEC-9).
/// </summary>
internal static class RuleHealthText
{
    /// <summary>The line that asks for a choice.</summary>
    public const string Prompt = "[w]rite the demotion into the rule file, [c]lear the local demotion, [s]kip, [q]uit? ";

    /// <summary>The line before the listing.</summary>
    public static string Header(int count) =>
        Text($"tenet review: {count} rule(s) with a local demotion or poor health (false-alarm rate above rules.max_false_alarm_rate):");

    /// <summary>The lines that show one listed rule.</summary>
    public static IReadOnlyList<string> Rule(RuleHealthListing listing)
    {
        var (report, rule) = (listing.Report, listing.Rule);
        var lines = new List<string>
        {
            rule is { } file
                ? Text($"rule {report.RuleId}: mode {RuleModes.ToText(file.Mode)} in its rule file")
                : Text($"rule {report.RuleId}: its rule file does not load"),
        };
        if (report.Demotion is { } demotion)
        {
            lines.Add(Text(
                $"  demoted locally to {RuleModes.ToText(demotion.DemotedTo)} on {demotion.At.UtcDateTime:yyyy-MM-dd} (false-alarm rate {demotion.FalseAlarmRate:0.00} over {demotion.Sample} reported)"));
        }

        lines.Add(Numbers(report));
        lines.Add(Text($"  to change the rule, edit {RuleHealthReview.RulePath(report.RuleId)} by hand, then run tenet rule test {report.RuleId}"));
        return lines;
    }

    /// <summary>The lines that show what a choice did.</summary>
    public static IReadOnlyList<string> Outcome(RuleHealthOutcome outcome) =>
        [Text($"tenet review: {outcome.Message}"), .. outcome.Notes.Select(note => Text($"tenet review: note: {note}"))];

    private static string Numbers(RuleHealthReport report)
    {
        var since = report.Demotion is null ? string.Empty : " since the demotion";
        if (report.Health is not { } health)
        {
            return Text($"  no warn or block violation{since} in the health window");
        }

        var rate = health.FalseAlarmRate is { } value
            ? string.Create(CultureInfo.InvariantCulture, $"rate {value:0.00}{(report.PoorHealth ? ", poor health" : string.Empty)}")
            : "too few reported to judge";
        return Text(
            $"  last {health.WindowDays} days{since}: {health.Reported} reported, {health.FalseAlarms} false alarm(s): mismatch {health.Mismatch}, not-wanted {health.NotWanted}, suppressed {health.Suppressed}, bypassed {health.Bypassed}; {rate}");
    }

    private static string Text(FormattableString text) => TerminalText.Escape(text.ToString(CultureInfo.InvariantCulture));
}
