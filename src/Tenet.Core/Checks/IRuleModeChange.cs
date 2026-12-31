using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Sets a rule's mode in its rule file (SPEC.md §4.1, §7.12; DECISIONS W4-d T4.9, T4.9-a6): the one shared implementation,
/// used by <c>tenet rule mode</c> (actor <see cref="RuleModeActor.Developer"/>) and by the <c>w</c> key of <c>tenet review</c>
/// (actor <see cref="RuleModeActor.Tenet"/>). Every move goes through <see cref="RuleModeLifecycle"/> (R-PAT-8, R-SEC-7).
/// </summary>
public interface IRuleModeChange
{
    /// <summary>
    /// Sets the mode of the rule <paramref name="ruleId"/> (a slug) to <paramref name="mode"/> as <paramref name="actor"/>;
    /// fails only when the rule file cannot be written.
    /// </summary>
    Task<Result<RuleModeChangeReport>> SetAsync(string ruleId, RuleMode mode, RuleModeActor actor, CancellationToken cancellationToken);
}
