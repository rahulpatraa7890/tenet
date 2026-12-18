using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Checks.Runs;

/// <summary>
/// The mode each rule runs in (SPEC.md §7.8 step 1, §7.12): the rule file's mode, lowered by the rule's local demotion,
/// except in CI, where the rule file's mode counts (§7.12 step 3). A demotion never raises a mode (R-SEC-7). Shared by the
/// check run and <c>tenet fix</c> (SPEC.md §7.19 step 5).
/// </summary>
internal sealed class EffectiveRuleModes(IRuleHealthStore health)
{
    /// <summary>Each rule's effective mode by rule id; a failure to read the demotions is the result's failure.</summary>
    public async Task<Result<Dictionary<string, RuleMode>>> ResolveAsync(IReadOnlyList<RuleFile> rules, bool ci, CancellationToken cancellationToken)
    {
        var modes = rules.ToDictionary(rule => rule.Id, rule => rule.Mode, StringComparer.Ordinal);
        if (ci || rules.All(rule => rule.Mode == RuleMode.Off))
        {
            return Result<Dictionary<string, RuleMode>>.Success(modes);
        }

        var demotions = await health.ListDemotionsAsync(cancellationToken).ConfigureAwait(false);
        if (!demotions.IsSuccess)
        {
            return Result<Dictionary<string, RuleMode>>.Failure(demotions.Error);
        }

        foreach (var demotion in demotions.Value)
        {
            if (modes.TryGetValue(demotion.RuleId, out var mode) && demotion.DemotedTo < mode)
            {
                modes[demotion.RuleId] = demotion.DemotedTo;
            }
        }

        return Result<Dictionary<string, RuleMode>>.Success(modes);
    }
}
