using Microsoft.Extensions.Logging;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Agent.Backtests;

/// <summary>
/// The backtest of SPEC.md §7.6 (FR-8; DECISIONS P3-6): the window of commits that change the rule's files, the past
/// catches in it, and the current hits in the working tree. Makes no LLM call (C5 labels are <see cref="IBacktestJudge"/>).
/// Git and the check engine come through their hardened adapters with their own time limits (R-PERF-4).
/// </summary>
public sealed class Backtester : IBacktester
{
    private readonly BacktestHistory history;
    private readonly PastCatchFinder pastCatches;
    private readonly CurrentHitFinder currentHits;
    private readonly int windowLimit;

    /// <summary>
    /// A backtester for the repository at <paramref name="repoRoot"/> reading at most <paramref name="windowLimit"/>
    /// commits (<c>learning.backtest_commits</c>) within <paramref name="limits"/>.
    /// </summary>
    public Backtester(
        IGitClient git,
        IGitHistory gitHistory,
        IGitIndexListing index,
        ICheckEngine engine,
        string repoRoot,
        int windowLimit,
        ILogger<Backtester> logger,
        BacktestLimits limits)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(gitHistory);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentOutOfRangeException.ThrowIfLessThan(windowLimit, 1);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(limits);
        history = new BacktestHistory(git, gitHistory, windowLimit, limits);
        pastCatches = new PastCatchFinder(git, gitHistory, engine, limits, logger);
        currentHits = new CurrentHitFinder(index, engine, repoRoot, limits);
        this.windowLimit = windowLimit;
    }

    /// <inheritdoc />
    public async Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var matcher = RuleFileMatcher.For(rule);
        var window = await history.ReadAsync(matcher, cancellationToken).ConfigureAwait(false);
        if (!window.IsSuccess)
        {
            return Result<BacktestEvidence>.Failure(window.Error);
        }

        var caught = await pastCatches.FindAsync(rule, window.Value.Commits, cancellationToken).ConfigureAwait(false);
        if (!caught.IsSuccess)
        {
            return Result<BacktestEvidence>.Failure(caught.Error);
        }

        var hits = await currentHits.FindAsync(rule, matcher, cancellationToken).ConfigureAwait(false);
        if (!hits.IsSuccess)
        {
            return Result<BacktestEvidence>.Failure(hits.Error);
        }

        var scanned = new BacktestWindow(
            window.Value.Commits.Count, windowLimit, window.Value.HistoryLimitReached, caught.Value.SkippedCommits, caught.Value.SkippedFiles);
        var evidence = BacktestEvidence.Create(scanned, caught.Value.Catches, hits.Value.Hits) with { CurrentHitsIncomplete = !hits.Value.Complete };
        return Result<BacktestEvidence>.Success(evidence);
    }
}
