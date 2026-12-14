using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Rule health, computed from violations on read, and the local demotions of <c>rule_local_demotions</c> (R-PAT-4;
/// SPEC.md §7.12; ARCHITECTURE.md §5; DECISIONS W4-d). A stored demotion is never raised (R-SEC-7). Each write is one
/// short <c>BEGIN IMMEDIATE</c> transaction (R-PERF-5). Every member also fails with DatabaseBusy.
/// </summary>
public interface IRuleHealthStore
{
    /// <summary>
    /// The health of every rule with a warn or block violation recorded in the <paramref name="windowDays"/> days up to
    /// <paramref name="now"/>, by rule id: reported is the number of those violations, and the false alarms are those with
    /// status wrong (mismatch), not_wanted, suppressed or bypassed, kept apart. The false-alarm rate is null when fewer
    /// than <paramref name="minSample"/> were reported (SPEC.md §7.12).
    /// </summary>
    Task<Result<IReadOnlyList<RuleHealth>>> ListHealthAsync(
        DateTimeOffset now, int windowDays, int minSample, CancellationToken cancellationToken);

    /// <summary>
    /// Every local demotion, by rule id. Whoever applies one takes the lower of the rule file's mode and the demotion's
    /// mode, so a demotion never raises a rule whose file was lowered after it was stored (SPEC.md §7.8 step 1, R-SEC-7).
    /// </summary>
    Task<Result<IReadOnlyList<RuleLocalDemotion>>> ListDemotionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stores <paramref name="demotion"/> (to warn or shadow), replacing the rule's demotion unless that would raise it
    /// (shadow back to warn): true when stored, false when refused, changing nothing. Fails with KeyFormatInvalid when the
    /// rule id is not a slug.
    /// </summary>
    Task<Result<bool>> DemoteAsync(RuleLocalDemotion demotion, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the rule's local demotion; false when none is stored. Fails with KeyFormatInvalid when the rule id is not a
    /// slug. Clearing a demotion can raise the rule's effective mode, so it is called only on an explicit developer action
    /// (<c>tenet rule mode</c>, or clearing it in <c>tenet review</c>), never by Tenet on its own (R-SEC-7).
    /// </summary>
    Task<Result<bool>> ClearDemotionAsync(string ruleId, CancellationToken cancellationToken);
}
