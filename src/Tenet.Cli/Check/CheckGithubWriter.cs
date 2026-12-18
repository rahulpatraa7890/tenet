using System.Globalization;
using Tenet.Checks.Runs;
using Tenet.Core.Domain;

namespace Tenet.Cli.Check;

/// <summary>
/// <c>--format github</c> (SPEC.md §2; DECISIONS W4-d T4.5 (4), W4-f T4.5-3): one workflow command per line on stdout, so
/// GitHub shows annotations on the pull request. A block violation is <c>::error</c>, a warn one <c>::warning</c>, with the
/// body <c>[&lt;rule-id&gt;] &lt;message&gt;</c> and no <c>tenet wrong</c> line; unused suppressions and notices are
/// <c>::notice</c>; a rule file that did not load and a failed rule test are <c>::error</c> with no file. Every command has
/// <c>title=tenet</c>; all text is escaped by <see cref="GithubCommandText"/>.
/// </summary>
internal sealed class CheckGithubWriter : ICheckReportWriter
{
    /// <inheritdoc/>
    public async Task WriteAsync(CheckReport report, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        foreach (var failure in report.RuleFileFailures)
        {
            await output.WriteLineAsync(Command("error", null, 0, failure.Error.Message)).ConfigureAwait(false);
        }

        if (report.RuleTests is { } tests)
        {
            foreach (var rule in tests.Rules.Where(rule => !rule.Passed))
            {
                await output.WriteLineAsync(Command("error", null, 0, $"fail {rule.RuleId}: {string.Join("; ", rule.Problems)}")).ConfigureAwait(false);
            }

            foreach (var problem in tests.TestProblems)
            {
                await output.WriteLineAsync(Command("error", null, 0, $"fail {problem}")).ConfigureAwait(false);
            }
        }

        foreach (var violation in report.Run.Reported)
        {
            var item = violation.Item;
            await output.WriteLineAsync(Command(
                violation.Mode == RuleMode.Block ? "error" : "warning", item.File.Value, item.Line, $"[{item.RuleId}] {item.Message.Value.TrimEnd('\n')}"))
                .ConfigureAwait(false);
        }

        foreach (var unused in report.Run.UnusedSuppressions)
        {
            await output.WriteLineAsync(Command(
                "notice", unused.File, unused.Line, string.Create(CultureInfo.InvariantCulture, $"unused-suppression {unused.File}:{unused.Line} tenet-ignore: {unused.RuleId}")))
                .ConfigureAwait(false);
        }

        foreach (var notice in report.Run.Notices)
        {
            await output.WriteLineAsync(Command("notice", notice.File, notice.Line, notice.Message)).ConfigureAwait(false);
        }
    }

    // `::<kind> file=<f>,line=<n>,title=tenet::<message>`; no file property when there is no file, no line for line 0.
    private static string Command(string kind, string? file, int line, string message)
    {
        var properties = new List<string>();
        if (file is not null)
        {
            properties.Add("file=" + GithubCommandText.Property(file));
            if (line > 0)
            {
                properties.Add(string.Create(CultureInfo.InvariantCulture, $"line={line}"));
            }
        }

        properties.Add("title=tenet");
        return $"::{kind} {string.Join(",", properties)}::{GithubCommandText.Data(message)}";
    }
}
