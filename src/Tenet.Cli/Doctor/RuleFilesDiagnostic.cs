using Tenet.Core.Checks;
using Tenet.Core.Doctor;

namespace Tenet.Cli.Doctor;

/// <summary>
/// Every rule file in <c>.tenet/rules</c> loads (SPEC.md §5.3, §7.14; DECISIONS T1.16-a, P3-1 m). A rule file that does
/// not load is a config error and is not enforced, so it fails. The store's messages name the file and a position,
/// never a value (R-ERR-5).
/// </summary>
internal sealed class RuleFilesDiagnostic(IRuleFileStore ruleFiles) : IDiagnostic
{
    private const string FixHint = "Correct or remove the rule files named; a rule file that does not load is not enforced.";

    /// <inheritdoc />
    public string Name => "rule-files";

    /// <inheritdoc />
    public async Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return DiagnosticResult.Fail(loaded.Error.Message, FixHint);
        }

        var (rules, failures) = loaded.Value;
        return failures.Count > 0
            ? DiagnosticResult.Fail(string.Join(' ', failures.Select(failure => failure.Error.Message)), FixHint)
            : rules.Count == 0
                ? DiagnosticResult.Ok("No rule files yet.")
                : DiagnosticResult.Ok(FormattableString.Invariant($"{rules.Count} rule files load."));
    }
}
