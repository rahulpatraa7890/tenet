using System.Globalization;
using Tenet.Core.Backtests;
using Tenet.Core.Text;

namespace Tenet.Cli.Backtest;

/// <summary>
/// The text <c>tenet backtest</c> prints (SPEC.md §7.6; DECISIONS P3-6 (i), (l)): the counts, one line per listed past
/// catch and current hit with 12-character commit ids (never a URL), then a line for each of skipped commits or files,
/// the history listing limit, and entries not listed, only when it applies.
/// </summary>
internal static class BacktestText
{
    private const int ShortSha = 12;

    /// <summary>The lines for the backtest of <paramref name="ruleId"/>.</summary>
    public static IReadOnlyList<string> Lines(string ruleId, BacktestEvidence evidence)
    {
        var lines = new List<string>
        {
            Text($"tenet: backtest {ruleId}: {evidence.PastCatchCount} past catch(es) in the last {evidence.CommitsScanned} commit(s) touching its files; {evidence.CurrentHitCount} current hit(s)."),
        };
        lines.AddRange(evidence.PastCatches.Select(caught =>
            Text($"past catch   {caught.Commit[..ShortSha]}  {caught.File}:{caught.Line}  (fixed in {caught.FixedBy[..ShortSha]})")));
        lines.AddRange(evidence.CurrentHits.Select(hit => Text($"current hit  {hit.File}:{hit.Line}")));
        if (evidence.SkippedCommits + evidence.SkippedFiles > 0)
        {
            lines.Add(Text($"tenet: backtest: {evidence.SkippedCommits} commit(s) and {evidence.SkippedFiles} file(s) were skipped as too large."));
        }

        if (evidence.HistoryLimitReached)
        {
            lines.Add("tenet: backtest: the history listing reached its 16 MiB limit; older commits were not read.");
        }

        if (evidence.CurrentHitsIncomplete)
        {
            lines.Add("tenet: backtest: not every tracked file could be listed (over 200,000 files, or a folder whose listing is over 1 MiB); current hits may be missing.");
        }

        var morePastCatches = evidence.PastCatchCount - evidence.PastCatches.Count;
        var moreCurrentHits = evidence.CurrentHitCount - evidence.CurrentHits.Count;
        if (morePastCatches + moreCurrentHits > 0)
        {
            lines.Add(Text($"tenet: backtest: {morePastCatches} more past catch(es) and {moreCurrentHits} more current hit(s) are not listed."));
        }

        return lines;
    }

    /// <summary>The last line of a candidate's backtest, once its evidence is stored (DECISIONS P3-6b (d)).</summary>
    public static string Stored(string candidateId) => Text($"tenet: backtest {candidateId}: evidence stored.");

    // R-SEC-9: file names and messages come from the repository, so every line is escaped before it is printed.
    private static string Text(FormattableString text) => TerminalText.Escape(text.ToString(CultureInfo.InvariantCulture));
}
