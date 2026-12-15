using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Rule health and local demotion (SPEC.md §7.12; FR-17; DECISIONS W4-f T4.10). Demotion is the only automatic mode change:
/// a rule whose false-alarm rate is above <c>rules.max_false_alarm_rate</c> is lowered one step on this machine, never
/// below shadow, and nothing here ever raises a mode (hard rule 12, R-SEC-7). CI never calls it.
/// </summary>
public interface IRuleHealthService
{
    /// <summary>
    /// Evaluates the rules a run touched, given as the mode each one's rule file sets, by rule id, and demotes one step
    /// (block to warn, warn to shadow) each whose rate is above the limit, starting from its effective mode (the lower of
    /// the file's mode and its local demotion). Returns the demotions applied by this call, in rule id order.
    /// </summary>
    Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateAsync(
        IReadOnlyDictionary<string, RuleMode> fileModes, CancellationToken cancellationToken);

    /// <summary>The rules with a local demotion or poor health (a rate above the limit), in rule id order.</summary>
    Task<Result<IReadOnlyList<RuleHealthReport>>> ListAsync(CancellationToken cancellationToken);
}
