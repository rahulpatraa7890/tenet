using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Checks.Health;

/// <summary>
/// Rule health and local demotion over <see cref="IRuleHealthStore"/> (SPEC.md §7.12; FR-17; DECISIONS W4-f T4.10). The
/// numbers come from the store's query (distinct breaks, only violations after a demotion); this class decides which
/// rules are poor and lowers each by one step. It never raises a mode: the store refuses a raise too (R-SEC-7).
/// </summary>
public sealed class RuleHealthService : IRuleHealthService
{
    private static readonly Dictionary<RuleMode, RuleMode> StepsDown = new()
    {
        [RuleMode.Block] = RuleMode.Warn,
        [RuleMode.Warn] = RuleMode.Shadow,
    };

    private readonly IRuleHealthStore store;
    private readonly RulesConfig config;
    private readonly IClock clock;

    public RuleHealthService(IRuleHealthStore store, RulesConfig config, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(clock);
        this.store = store;
        this.config = config;
        this.clock = clock;
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateAsync(
        IReadOnlyDictionary<string, RuleMode> fileModes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileModes);
        if (fileModes.Count == 0)
        {
            return Result<IReadOnlyList<RuleDemotionNotice>>.Success([]);
        }

        var now = clock.UtcNow;
        var read = await ReadAsync(now, cancellationToken).ConfigureAwait(false);
        if (!read.IsSuccess)
        {
            return Result<IReadOnlyList<RuleDemotionNotice>>.Failure(read.Error);
        }

        var (health, demotions) = read.Value;
        var notices = new List<RuleDemotionNotice>();
        foreach (var rule in health.Where(rule => fileModes.ContainsKey(rule.RuleId) && IsPoor(rule)))
        {
            var demoted = demotions.GetValueOrDefault(rule.RuleId)?.DemotedTo;
            if (OneStepDown(Effective(fileModes[rule.RuleId], demoted)) is not { } next)
            {
                continue;
            }

            var stored = await store.DemoteAsync(
                new RuleLocalDemotion(rule.RuleId, next, rule.FalseAlarmRate!.Value, rule.Reported, now), cancellationToken).ConfigureAwait(false);
            if (!stored.IsSuccess)
            {
                return Result<IReadOnlyList<RuleDemotionNotice>>.Failure(stored.Error);
            }

            if (stored.Value)
            {
                notices.Add(new RuleDemotionNotice(rule.RuleId, next, rule.FalseAlarms, rule.Reported));
            }
        }

        return Result<IReadOnlyList<RuleDemotionNotice>>.Success(notices);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<RuleHealthReport>>> ListAsync(CancellationToken cancellationToken)
    {
        var read = await ReadAsync(clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (!read.IsSuccess)
        {
            return Result<IReadOnlyList<RuleHealthReport>>.Failure(read.Error);
        }

        var (health, demotions) = read.Value;
        var byId = health.ToDictionary(rule => rule.RuleId, StringComparer.Ordinal);
        return Result<IReadOnlyList<RuleHealthReport>>.Success(
        [
            .. byId.Keys.Concat(demotions.Keys)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(id => new RuleHealthReport(
                    id, byId.GetValueOrDefault(id), demotions.GetValueOrDefault(id), byId.GetValueOrDefault(id) is { } rule && IsPoor(rule)))
                .Where(report => report.Demotion is not null || report.PoorHealth),
        ]);
    }

    // The lower of the rule file's mode and its local demotion (SPEC.md §7.8 step 1).
    private static RuleMode Effective(RuleMode fileMode, RuleMode? demotedTo) =>
        demotedTo is { } demoted && demoted < fileMode ? demoted : fileMode;

    // Block to warn, warn to shadow; never below shadow, and an off rule is not run (SPEC.md §7.12 step 1).
    private static RuleMode? OneStepDown(RuleMode mode) =>
        StepsDown.TryGetValue(mode, out var lower) ? lower : null;

    private bool IsPoor(RuleHealth rule) => rule.FalseAlarmRate is { } rate && rate > config.MaxFalseAlarmRate;

    private async Task<Result<(IReadOnlyList<RuleHealth> Health, Dictionary<string, RuleLocalDemotion> Demotions)>> ReadAsync(
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var health = await store.ListHealthAsync(now, config.HealthWindowDays, config.HealthMinSample, cancellationToken).ConfigureAwait(false);
        if (!health.IsSuccess)
        {
            return Result<(IReadOnlyList<RuleHealth>, Dictionary<string, RuleLocalDemotion>)>.Failure(health.Error);
        }

        var demotions = await store.ListDemotionsAsync(cancellationToken).ConfigureAwait(false);
        return demotions.IsSuccess
            ? Result<(IReadOnlyList<RuleHealth>, Dictionary<string, RuleLocalDemotion>)>.Success(
                (health.Value, demotions.Value.ToDictionary(demotion => demotion.RuleId, StringComparer.Ordinal)))
            : Result<(IReadOnlyList<RuleHealth>, Dictionary<string, RuleLocalDemotion>)>.Failure(demotions.Error);
    }
}
