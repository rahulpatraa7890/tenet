using System.Text.Json;
using Tenet.Checks.Runs;
using Tenet.Core.Domain;

namespace Tenet.Cli.Check;

/// <summary>
/// <c>--format json</c> (DECISIONS W4-d T4.5 (5), W4-f T4.5-3): the version 1 report on stdout; shadow violations are left
/// out (the check run never reports them). Text is written as stored (redacted); JSON escaping keeps it data.
/// </summary>
internal sealed class CheckJsonWriter : ICheckReportWriter
{
    /// <inheritdoc/>
    public async Task WriteAsync(CheckReport report, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        var json = new CheckReportJson(
            1,
            [
                .. report.Run.Reported.Select(violation => new CheckViolationJson(
                    violation.Item.ViolationId,
                    violation.Item.RuleId,
                    violation.Mode == RuleMode.Block ? "block" : "warn",
                    violation.Item.File.Value,
                    violation.Item.Line,
                    violation.Item.Message.Value)),
            ],
            [.. report.Run.UnusedSuppressions.Select(unused => new CheckUnusedSuppressionJson(unused.File, unused.Line, unused.RuleId))],
            [
                .. report.RuleFileFailures.Select(failure => new CheckNoticeJson(RuleFileFailureText.File(failure), 0, failure.Error.Message)),
                .. report.Run.Notices.Select(notice => new CheckNoticeJson(notice.File, notice.Line, notice.Message)),
            ],
            report.RuleTests is { } tests
                ? new CheckRuleTestsJson(
                    tests.Rules.Count(rule => rule.Passed),
                    [
                        .. tests.Rules.Where(rule => !rule.Passed).Select(rule => new CheckRuleTestFailureJson(rule.RuleId, rule.Problems)),
                        .. tests.TestProblems.Select(problem => new CheckRuleTestFailureJson(null, [problem])),
                    ])
                : null);
        await output.WriteLineAsync(JsonSerializer.Serialize(json, CheckJsonContext.Default.CheckReportJson)).ConfigureAwait(false);
    }
}
