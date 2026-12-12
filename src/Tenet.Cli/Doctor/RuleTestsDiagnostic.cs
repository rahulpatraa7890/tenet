using System.Globalization;
using Tenet.Checks.AstGrep;
using Tenet.Checks.RuleTests;
using Tenet.Core.Doctor;

namespace Tenet.Cli.Doctor;

/// <summary>
/// Every rule test passes (SPEC.md §5.4, §7.14; DECISIONS T1.16-a, P3-3 g): it fails on a failing, missing, orphan or
/// unloadable test file, and with the engine's error when ast-grep cannot run. With no rule and no test file, ast-grep
/// is not started. Rule files that do not load are the <c>rule-files</c> check's report. Reads only: each case reaches
/// ast-grep on standard input.
/// </summary>
internal sealed class RuleTestsDiagnostic(RuleTestSuite suite, AstGrepPaths astGrep) : IDiagnostic
{
    private const string FixHint = "Run tenet rule test for the details, then correct the rule or its test file in .tenet/rules/tests.";
    private const string EngineFixHint = "Reinstall Tenet so the bundled ast-grep and sgconfig.yml are beside tenet, then run tenet rule test.";

    /// <inheritdoc />
    public string Name => "rule-tests";

    /// <inheritdoc />
    public async Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var ran = await suite.RunAsync(null, cancellationToken).ConfigureAwait(false);
        if (!ran.IsSuccess)
        {
            return DiagnosticResult.Fail($"The rule tests could not run: {BundledAstGrep.Explain(ran.Error, astGrep)}", EngineFixHint);
        }

        var report = ran.Value;
        var problems = report.Rules
            .Where(rule => !rule.Passed)
            .Select(rule => $"{rule.RuleId}: {string.Join("; ", rule.Problems)}.")
            .Concat(report.TestProblems)
            .ToList();
        return problems.Count > 0
            ? DiagnosticResult.Fail(string.Join(' ', problems), FixHint)
            : report.Rules.Count == 0
                ? DiagnosticResult.Ok("No rule tests yet.")
                : DiagnosticResult.Ok(string.Create(CultureInfo.InvariantCulture, $"{report.Rules.Count} rules pass their tests."));
    }
}
