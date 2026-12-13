using Tenet.Core.Checks;
using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Agent.Backtests;

/// <summary>
/// Finds a backtest's window (SPEC.md §7.6; DECISIONS P3-6 (c)): the newest <c>learning.backtest_commits</c> commits of
/// the first-parent history that change a file the rule applies to, read in pages until the window is full, the history
/// ends, or the listing reaches its byte limit, which is recorded and is not a failure.
/// </summary>
internal sealed class BacktestHistory(IGitClient git, IGitHistory history, int windowLimit, BacktestLimits limits)
{
    /// <summary>The window, oldest first, and whether the listing stopped at its limit.</summary>
    public async Task<Result<BacktestHistoryWindow>> ReadAsync(RuleFileMatcher matcher, CancellationToken cancellationToken)
    {
        var hasHead = await git.HasHeadCommitAsync(cancellationToken).ConfigureAwait(false);
        if (!hasHead.IsSuccess)
        {
            return Result<BacktestHistoryWindow>.Failure(hasHead.Error);
        }

        var window = new List<WindowCommit>();
        var limitReached = false;
        var used = 0;
        for (var skip = 0; hasHead.Value && window.Count < windowLimit; skip += limits.HistoryPage)
        {
            if (used >= limits.HistoryBytes)
            {
                limitReached = true;
                break;
            }

            var page = await history.FirstParentHistoryAsync(skip, limits.HistoryPage, limits.HistoryBytes - used, cancellationToken).ConfigureAwait(false);
            if (!page.IsSuccess)
            {
                if (page.Error.Code != ErrorCode.ProcessOutputTooLarge)
                {
                    return Result<BacktestHistoryWindow>.Failure(page.Error);
                }

                limitReached = true;
                break;
            }

            used += page.Value.OutputBytes;
            foreach (var commit in page.Value.Commits)
            {
                var files = commit.Files.Where(matcher.Matches).ToArray();
                if (files.Length > 0 && window.Count < windowLimit)
                {
                    window.Add(new WindowCommit(commit, files));
                }
            }

            if (page.Value.Commits.Count < limits.HistoryPage)
            {
                break;
            }
        }

        window.Reverse();
        return Result<BacktestHistoryWindow>.Success(new BacktestHistoryWindow(window, limitReached));
    }
}

/// <summary>The window commits, oldest first, and whether the history listing reached its limit.</summary>
internal sealed record BacktestHistoryWindow(IReadOnlyList<WindowCommit> Commits, bool HistoryLimitReached);

/// <summary>A window commit and the changed files the rule applies to.</summary>
internal sealed record WindowCommit(HistoryCommit Commit, IReadOnlyList<string> Files);
