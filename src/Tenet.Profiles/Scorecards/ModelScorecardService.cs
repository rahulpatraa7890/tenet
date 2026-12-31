using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Profiles.Scorecards;

/// <summary>
/// The report of <c>tenet profiles --scorecard</c> (SPEC.md §7.21; FR-26): reads the live AI edits and the breaks a
/// hook recorded of the last <c>rules.health_window_days</c> days and the rules that load now, and has
/// <see cref="IModelScorecard"/> compute. Fails with a store's error, DatabaseBusy among them; a rule file that does
/// not load is reported, never a failure.
/// </summary>
public sealed class ModelScorecardService
{
    private readonly ScorecardStores? stores;
    private readonly IRuleFileStore ruleFiles;
    private readonly IModelScorecard scorecard;
    private readonly IClock clock;
    private readonly int windowDays;

    /// <summary>
    /// Reads <paramref name="stores"/>, null when the repository has no database yet (no data; it is not created), over
    /// the <paramref name="windowDays"/> days up to <paramref name="clock"/>'s now.
    /// </summary>
    public ModelScorecardService(ScorecardStores? stores, IRuleFileStore ruleFiles, IModelScorecard scorecard, IClock clock, int windowDays)
    {
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(scorecard);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThan(windowDays, 1);
        this.stores = stores;
        this.ruleFiles = ruleFiles;
        this.scorecard = scorecard;
        this.clock = clock;
        this.windowDays = windowDays;
    }

    /// <summary>The scorecard up to now, with the rule files that did not load.</summary>
    public async Task<Result<ScorecardReport>> ReportAsync(CancellationToken cancellationToken)
    {
        // A rules folder that does not load (a link, too many files) loads no rule: one failure, as in tenet check.
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        var rules = loaded.IsSuccess ? loaded.Value : new RuleFileSet([], [new RuleFileFailure(null, loaded.Error)]);
        if (stores is null)
        {
            return Report(new ScorecardInput(windowDays, [], [], rules.Rules), rules);
        }

        var now = clock.UtcNow;
        var edits = await stores.Edits.ListLiveAsync(now, windowDays, cancellationToken).ConfigureAwait(false);
        if (!edits.IsSuccess)
        {
            return Result<ScorecardReport>.Failure(edits.Error);
        }

        var breaks = await stores.Breaks.ListByDayAsync(now, windowDays, cancellationToken).ConfigureAwait(false);
        if (!breaks.IsSuccess)
        {
            return Result<ScorecardReport>.Failure(breaks.Error);
        }

        var demotions = await stores.Health.ListDemotionsAsync(cancellationToken).ConfigureAwait(false);
        return demotions.IsSuccess
            ? Report(new ScorecardInput(windowDays, edits.Value, breaks.Value, InForce(rules.Rules, demotions.Value)), rules)
            : Result<ScorecardReport>.Failure(demotions.Error);
    }

    // SPEC.md §7.12: a local demotion lowers a rule's mode and never raises it (R-SEC-7).
    private static List<RuleFile> InForce(IReadOnlyList<RuleFile> rules, IReadOnlyList<RuleLocalDemotion> demotions)
    {
        var demotedTo = demotions.ToDictionary(demotion => demotion.RuleId, demotion => demotion.DemotedTo, StringComparer.Ordinal);
        return [.. rules.Select(rule => demotedTo.TryGetValue(rule.Id, out var mode) && mode < rule.Mode ? rule with { Mode = mode } : rule)];
    }

    private Result<ScorecardReport> Report(ScorecardInput input, RuleFileSet rules) =>
        Result<ScorecardReport>.Success(new ScorecardReport(scorecard.Compute(input), rules.Failures));
}
