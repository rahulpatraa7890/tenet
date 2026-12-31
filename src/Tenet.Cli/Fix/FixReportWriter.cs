using System.Globalization;
using Tenet.Checks.Fixes;
using Tenet.Core.Text;

namespace Tenet.Cli.Fix;

/// <summary>
/// The output of <c>tenet fix</c> (SPEC.md §7.19; DECISIONS W4-f T4.15-5). On stdout: under <c>--dry-run</c> a unified diff
/// with no context lines (<c>-U0</c>) per file; otherwise <c>fixed &lt;file&gt;: &lt;n&gt; change(s) (&lt;rule ids&gt;)</c> per
/// file, then <c>tenet: fix: &lt;f&gt; file(s) changed.</c>; with nothing to fix, <c>tenet: fix: nothing to fix.</c>. On
/// stderr: rule files that did not load, notices, files that could not be fixed and fixes left out because they overlap
/// another fix (DECISIONS T4.15-a2). Repository text (paths, code) is
/// escaped for the terminal (R-SEC-9).
/// </summary>
internal static class FixReportWriter
{
    /// <summary>Writes <paramref name="report"/> of a run with or without <paramref name="dryRun"/>.</summary>
    public static async Task WriteAsync(FixReport report, bool dryRun, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        foreach (var failure in report.RuleFileFailures)
        {
            await error.WriteLineAsync(Line($"tenet: rule file not loaded: {failure.Error.Message}")).ConfigureAwait(false);
        }

        foreach (var notice in report.Notices)
        {
            await error.WriteLineAsync(Line(notice.Line > 0
                ? string.Create(CultureInfo.InvariantCulture, $"tenet: {notice.File}:{notice.Line}: {notice.Message}")
                : $"tenet: {notice.Message}")).ConfigureAwait(false);
        }

        foreach (var failed in report.Failed)
        {
            await error.WriteLineAsync(Line($"tenet: fix: could not fix {failed.File}: {failed.Reason}")).ConfigureAwait(false);
        }

        foreach (var file in report.Fixed)
        {
            foreach (var ruleId in file.LeftOutRuleIds)
            {
                await error.WriteLineAsync(Line($"tenet: fix: {file.File}: a fix of rule {ruleId} overlaps another fix and was left out; run tenet fix again")).ConfigureAwait(false);
            }
        }

        foreach (var file in report.Fixed)
        {
            await output.WriteAsync(dryRun ? Diff(file) : Line(Changed(file)) + "\n").ConfigureAwait(false);
        }

        if (report.Fixed.Count == 0 && report.Failed.Count == 0)
        {
            await output.WriteAsync("tenet: fix: nothing to fix.\n").ConfigureAwait(false);
        }
        else if (!dryRun)
        {
            await output.WriteAsync(string.Create(CultureInfo.InvariantCulture, $"tenet: fix: {report.Fixed.Count} file(s) changed.\n")).ConfigureAwait(false);
        }
    }

    private static string Changed(FixedFile file) =>
        string.Create(CultureInfo.InvariantCulture, $"fixed {file.File}: {file.Changes} change(s) ({string.Join(", ", file.RuleIds)})");

    // A unified diff with no context lines; a range of one line is written as its start alone, and an empty range starts at
    // the line before it, as git writes them.
    private static string Diff(FixedFile file)
    {
        var diff = new System.Text.StringBuilder();
        diff.Append(Line($"--- a/{file.File}")).Append('\n').Append(Line($"+++ b/{file.File}")).Append('\n');
        foreach (var hunk in file.Hunks)
        {
            diff.Append(CultureInfo.InvariantCulture, $"@@ -{Range(hunk.OldStart, hunk.OldLines.Count)} +{Range(hunk.NewStart, hunk.NewLines.Count)} @@\n");
            foreach (var removed in hunk.OldLines)
            {
                diff.Append('-').Append(TerminalText.Escape(removed)).Append('\n');
            }

            foreach (var added in hunk.NewLines)
            {
                diff.Append('+').Append(TerminalText.Escape(added)).Append('\n');
            }
        }

        return diff.ToString();
    }

    private static string Range(int start, int count) => count switch
    {
        0 => string.Create(CultureInfo.InvariantCulture, $"{start - 1},0"),
        1 => start.ToString(CultureInfo.InvariantCulture),
        _ => string.Create(CultureInfo.InvariantCulture, $"{start},{count}"),
    };

    private static string Line(string text) => TerminalText.Escape(text.ReplaceLineEndings(" "));
}
