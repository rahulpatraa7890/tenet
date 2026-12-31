using Microsoft.Extensions.Logging;
using Tenet.Checks.Runs;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Checks.Fixes;

/// <summary>
/// Finds the hits <c>tenet fix</c> fixes (SPEC.md §7.19 step 5; DECISIONS W4-f T4.15-3), as <c>tenet check</c> finds them:
/// the rules whose effective mode (after any local demotion) is <c>warn</c> or <c>block</c> and that have a
/// <c>check.fix</c>; one engine run; hits a developer marked wrong or not wanted left out; then the hit filters (changed
/// lines, then <c>tenet-ignore</c> suppression, which is honoured). Nothing is recorded: hits found here are not violations.
/// </summary>
public sealed class FixHitFinder
{
    private readonly ICheckEngine engine;
    private readonly IHitFilter filters;
    private readonly EffectiveRuleModes modes;
    private readonly MarkedHits marks;
    private readonly HitKeys keys;

    /// <summary>A finder; <paramref name="filters"/> is the check run's hit filter chain, changed lines first.</summary>
    public FixHitFinder(
        ICheckEngine engine, IHitFilter filters, IRuleHealthStore health, IViolationStore violations, IGuardedFiles files, IRedactor redactor, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(violations);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(logger);
        this.engine = engine;
        this.filters = filters;
        modes = new EffectiveRuleModes(health);
        marks = new MarkedHits(violations, redactor);
        keys = new HitKeys(files, redactor, logger);
    }

    /// <summary>
    /// The hits to fix among <paramref name="rules"/> in the repo-relative <paramref name="files"/>; with
    /// <paramref name="changedLines"/> null every line counts. An engine or database failure is the result's failure.
    /// </summary>
    public async Task<Result<FixHits>> FindAsync(
        string repositoryRoot, IReadOnlyList<RuleFile> rules, IReadOnlyList<string> files, ChangedLines? changedLines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(files);
        var effective = await modes.ResolveAsync(rules, ci: false, cancellationToken).ConfigureAwait(false);
        if (!effective.IsSuccess)
        {
            return Result<FixHits>.Failure(effective.Error);
        }

        var fixable = rules.Where(rule => rule.Fix is not null && effective.Value[rule.Id] is RuleMode.Warn or RuleMode.Block).ToList();
        var matched = files.Where(file => fixable.Any(rule => RuleFileMatcher.For(rule.Check).Matches(file))).Distinct(StringComparer.Ordinal).ToList();
        if (matched.Count == 0)
        {
            return Result<FixHits>.Success(new FixHits([], [], []));
        }

        var run = await engine.RunAsync([.. fixable.Select(rule => rule.Check)], repositoryRoot, matched, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<FixHits>.Failure(run.Error);
        }

        if (run.Value.Any(hit => !fixable.Any(rule => rule.Id == hit.RuleId)))
        {
            return Result<FixHits>.Failure(new Error(
                ErrorCode.CheckEngineFailed, "The check engine reported a rule it was not asked to run, so the result cannot be trusted."));
        }

        var keyed = keys.Key(repositoryRoot, run.Value, new Dictionary<string, string>(StringComparer.Ordinal));
        var marked = await marks.FindAsync(keyed, cancellationToken).ConfigureAwait(false);
        if (!marked.IsSuccess)
        {
            return Result<FixHits>.Failure(marked.Error);
        }

        var unmarked = keyed.Where(key => !marked.Value.Contains((key.Hit.RuleId, key.Hit.File, key.ContentHash))).Select(key => key.Hit).ToList();
        var filtered = filters.Filter(unmarked, new HitFilterContext(repositoryRoot, changedLines));
        return Result<FixHits>.Success(new FixHits(filtered.Kept, filtered.Notices, fixable));
    }
}

