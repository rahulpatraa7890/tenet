using System.Globalization;
using Tenet.Checks.Runs;
using Tenet.Core.Checks;
using Tenet.Core.Text;

namespace Tenet.Cli.Check;

/// <summary>
/// <c>--format text</c> (DECISIONS W4-d T4.5 (5), W4-f T4.5-3): the developer's failure message of SPEC.md §4.3 on stdout,
/// nothing when nothing is broken; rule files that did not load, notices, unused suppressions and, under <c>--ci</c>, the
/// rule tests' <c>fail</c> lines and summary on stderr. Repository text is escaped for the terminal (R-SEC-9).
/// </summary>
internal sealed class CheckTextWriter(IFailureMessageRenderer renderer) : ICheckReportWriter
{
    /// <inheritdoc/>
    public async Task WriteAsync(CheckReport report, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        foreach (var failure in report.RuleFileFailures)
        {
            await error.WriteLineAsync(Line($"tenet: rule file not loaded: {failure.Error.Message}")).ConfigureAwait(false);
        }

        foreach (var notice in report.Run.Notices)
        {
            await error.WriteLineAsync(Line(notice.Line > 0
                ? string.Create(CultureInfo.InvariantCulture, $"tenet: {notice.File}:{notice.Line}: {notice.Message}")
                : $"tenet: {notice.Message}")).ConfigureAwait(false);
        }

        foreach (var unused in report.Run.UnusedSuppressions)
        {
            await error.WriteLineAsync(Line(string.Create(CultureInfo.InvariantCulture, $"unused-suppression {unused.File}:{unused.Line} tenet-ignore: {unused.RuleId}")))
                .ConfigureAwait(false);
        }

        if (report.RuleTests is { } tests)
        {
            foreach (var rule in tests.Rules.Where(rule => !rule.Passed))
            {
                await error.WriteLineAsync(Line($"fail {rule.RuleId}: {string.Join("; ", rule.Problems)}")).ConfigureAwait(false);
            }

            foreach (var problem in tests.TestProblems)
            {
                await error.WriteLineAsync(Line($"fail {problem}")).ConfigureAwait(false);
            }

            var passed = tests.Rules.Count(rule => rule.Passed);
            var failed = tests.Rules.Count - passed + tests.TestProblems.Count;
            await error.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"tenet check: rule tests: {passed} passed, {failed} failed.")).ConfigureAwait(false);
        }

        if (report.Run.Reported.Count > 0)
        {
            await output.WriteAsync(renderer.Render([.. report.Run.Reported.Select(violation => violation.Item)], FailureAudience.Developer)).ConfigureAwait(false);
        }
    }

    private static string Line(string text) => TerminalText.Escape(text.ReplaceLineEndings(" "));
}
