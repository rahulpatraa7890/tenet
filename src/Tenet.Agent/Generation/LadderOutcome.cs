using Tenet.Core.Checks;

namespace Tenet.Agent.Generation;

/// <summary>
/// The outcome of one run of the validation ladder: the validated check, or the reason the attempt failed, in Tenet's
/// own words (SPEC.md §7.5 step 3).
/// </summary>
/// <param name="Check">The check that passed every step, or null.</param>
/// <param name="Reason">Why the attempt failed, or null when it passed.</param>
internal sealed record LadderOutcome(RuleCheck? Check, string? Reason)
{
    public static LadderOutcome Passed(RuleCheck check) => new(check, null);

    public static LadderOutcome Failed(string reason) => new(null, reason);
}
