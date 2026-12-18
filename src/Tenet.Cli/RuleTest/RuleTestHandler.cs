using System.Globalization;
using Tenet.Checks.AstGrep;
using Tenet.Checks.RuleTests;
using Tenet.Core.Checks;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.RuleTest;

/// <summary>
/// Runs <see cref="RuleTestSuite"/> and prints its report (SPEC.md §5.4; DECISIONS P3-3 e): one line per rule, one
/// <c>fail</c> line per file problem, then a summary, all on stdout with repository text escaped. Exit codes per SPEC.md
/// §4: 0 everything passed; 1 a test failed, a file is missing or did not load, or the id is unknown; 2 an id that is
/// not a slug; 3 the check engine failed (on stderr).
/// </summary>
internal sealed class RuleTestHandler
{
    private readonly RuleTestSuite suite;
    private readonly AstGrepPaths astGrep;
    private readonly TextWriter output;
    private readonly TextWriter error;

    public RuleTestHandler(RuleTestSuite suite, AstGrepPaths astGrep, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(astGrep);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        this.suite = suite;
        this.astGrep = astGrep;
        this.output = output;
        this.error = error;
    }

    /// <summary>Tests every rule, or only <paramref name="ruleId"/>, and returns the exit code.</summary>
    public async Task<int> RunAsync(string? ruleId, CancellationToken cancellationToken)
    {
        if (ruleId is not null && !RuleId.IsValid(ruleId))
        {
            await error.WriteLineAsync(
                $"tenet rule test: '{TerminalText.Escape(ruleId)}' is not a rule id: an id is a slug of lowercase letters, digits and single dashes, at most {RuleId.MaxLength} characters, not only digits.")
                .ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var ran = await suite.RunAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (!ran.IsSuccess)
        {
            await error.WriteLineAsync(
                $"tenet rule test: the rule tests could not run: {TerminalText.Escape(BundledAstGrep.Explain(ran.Error, astGrep).ReplaceLineEndings(" "))}")
                .ConfigureAwait(false);
            return VerbExitCode.InternalFailure;
        }

        var report = ran.Value;
        foreach (var rule in report.Rules)
        {
            await WriteAsync(rule.Passed
                ? string.Create(CultureInfo.InvariantCulture, $"pass {rule.RuleId}: {rule.ValidCases} valid, {rule.InvalidCases} invalid cases")
                : $"fail {rule.RuleId}: {string.Join("; ", rule.Problems)}").ConfigureAwait(false);
        }

        foreach (var problem in report.RuleFileProblems.Concat(report.TestProblems))
        {
            await WriteAsync($"fail {problem}").ConfigureAwait(false);
        }

        var passed = report.Rules.Count(rule => rule.Passed);
        var failed = report.Rules.Count - passed + report.RuleFileProblems.Count + report.TestProblems.Count;
        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"tenet rule test: {passed} passed, {failed} failed.")).ConfigureAwait(false);
        return report.Passed ? VerbExitCode.Success : VerbExitCode.NotDone;
    }

    private Task WriteAsync(string line) => output.WriteLineAsync(TerminalText.Escape(line.ReplaceLineEndings(" ")));
}
