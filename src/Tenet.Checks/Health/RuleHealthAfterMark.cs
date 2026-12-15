using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.Health;

/// <summary>
/// The health evaluation at the end of <c>tenet wrong</c> (SPEC.md §7.12; DECISIONS W4-f T4.9-1, T4.10-1; T4.9-a4,
/// T4.10-r3): only the marked violation's rule is evaluated, from the mode its rule file sets. A rule whose file does not
/// load has no mode to start from, so it is not evaluated.
/// </summary>
public sealed class RuleHealthAfterMark
{
    private readonly IRuleFileStore ruleFiles;
    private readonly IRuleHealthService health;

    public RuleHealthAfterMark(IRuleFileStore ruleFiles, IRuleHealthService health)
    {
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(health);
        this.ruleFiles = ruleFiles;
        this.health = health;
    }

    /// <summary>The demotion applied to <paramref name="ruleId"/>, if any; the failure is the rules folder's or the database's.</summary>
    public async Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateAsync(string ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Result<IReadOnlyList<RuleDemotionNotice>>.Failure(loaded.Error);
        }

        return loaded.Value.Rules.FirstOrDefault(rule => rule.Id == ruleId) is { } file
            ? await health.EvaluateAsync(new Dictionary<string, RuleMode>(StringComparer.Ordinal) { [ruleId] = file.Mode }, cancellationToken)
                .ConfigureAwait(false)
            : Result<IReadOnlyList<RuleDemotionNotice>>.Success([]);
    }
}
