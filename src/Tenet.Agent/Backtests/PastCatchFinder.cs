using System.Text;
using Microsoft.Extensions.Logging;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Agent.Backtests;

/// <summary>
/// Finds the past catches of a window (SPEC.md §7.6; DECISIONS P3-6 (e), (f)). Window commits are taken oldest first. A
/// hit on a line a commit added is followed through the later commits' diffs of the same path; it is a catch of the
/// commit that changes or removes the line when that commit's replacement lines hold no hit of the rule. Deleting the
/// file (and so renaming it) removes every followed line. Over-limit commits and file versions are skipped and counted.
/// </summary>
internal sealed partial class PastCatchFinder(IGitClient git, IGitHistory history, ICheckEngine engine, BacktestLimits limits, ILogger logger)
{
    /// <summary>The past catches of <paramref name="window"/> in the order they were found, and what was skipped.</summary>
    public async Task<Result<PastCatches>> FindAsync(RuleCheck rule, IReadOnlyList<WindowCommit> window, CancellationToken cancellationToken)
    {
        var followed = new Dictionary<string, List<FollowedHit>>(StringComparer.Ordinal);
        var catches = new List<PastCatch>();
        int skippedCommits = 0, skippedFiles = 0;
        foreach (var (commit, files) in window)
        {
            var changes = await history.CommitChangesAsync(commit.Sha, commit.FirstParent, files, limits.DiffBytes, cancellationToken).ConfigureAwait(false);
            if (!changes.IsSuccess)
            {
                if (changes.Error.Code != ErrorCode.ProcessOutputTooLarge)
                {
                    return Result<PastCatches>.Failure(changes.Error);
                }

                CommitSkipped(logger, commit.Sha, limits.DiffBytes);
                skippedCommits++;
                foreach (var file in files)
                {
                    followed.Remove(file);
                }

                continue;
            }

            var byPath = new Dictionary<string, FileLineChanges>(StringComparer.Ordinal);
            foreach (var file in changes.Value)
            {
                byPath.TryAdd(file.Path, file);
            }

            foreach (var file in files)
            {
                if (!byPath.TryGetValue(file, out var fileChanges))
                {
                    continue;
                }

                var step = await StepAsync(rule, commit.Sha, fileChanges, followed.GetValueOrDefault(file) ?? [], catches, cancellationToken)
                    .ConfigureAwait(false);
                if (!step.IsSuccess)
                {
                    return Result<PastCatches>.Failure(step.Error);
                }

                if (step.Value is { } stillFollowed)
                {
                    followed[file] = stillFollowed;
                }
                else
                {
                    followed.Remove(file);
                    skippedFiles += fileChanges.Deleted ? 0 : 1;
                }
            }
        }

        return Result<PastCatches>.Success(new PastCatches(catches, skippedCommits, skippedFiles));
    }

    // One file in one commit: the hits followed so far either become catches, move with the lines above them, or are
    // dropped; the hits on the lines this commit added are followed from now on. Null: nothing is followed in the file any
    // more (it was deleted, or this version was skipped as too large).
    private async Task<Result<List<FollowedHit>?>> StepAsync(
        RuleCheck rule, string sha, FileLineChanges file, List<FollowedHit> followed, List<PastCatch> catches, CancellationToken cancellationToken)
    {
        if (file.Deleted)
        {
            catches.AddRange(followed.Select(hit => hit.CaughtBy(sha)));
            return Result<List<FollowedHit>?>.Success(null);
        }

        var needsText = file.Changes.Any(change => change.NewCount > 0) || followed.Any(hit => ChangedRange(file, hit.Line) is not null);
        var hitLines = new SortedSet<int>();
        if (needsText)
        {
            var hits = await HitLinesAsync(rule, sha, file.Path, cancellationToken).ConfigureAwait(false);
            if (!hits.IsSuccess)
            {
                return Result<List<FollowedHit>?>.Failure(hits.Error);
            }

            if (hits.Value is null)
            {
                return Result<List<FollowedHit>?>.Success(null);
            }

            hitLines = hits.Value;
        }

        var next = new List<FollowedHit>();
        foreach (var hit in followed)
        {
            if (ChangedRange(file, hit.Line) is { } change)
            {
                if (!hitLines.Any(line => line >= change.NewStart && line < change.NewStart + change.NewCount))
                {
                    catches.Add(hit.CaughtBy(sha));
                }
            }
            else
            {
                next.Add(hit with { Line = hit.Line + Shift(file, hit.Line) });
            }
        }

        next.AddRange(hitLines
            .Where(line => file.Changes.Any(change => change.NewCount > 0 && line >= change.NewStart && line < change.NewStart + change.NewCount))
            .Select(line => new FollowedHit(sha, file.Path, line, line)));
        next.Sort((left, right) => left.Line.CompareTo(right.Line));
        return Result<List<FollowedHit>?>.Success(next);
    }

    // The lines of the rule's hits in the file as the commit has it; null when the version is over the size limit.
    private async Task<Result<SortedSet<int>?>> HitLinesAsync(RuleCheck rule, string sha, string path, CancellationToken cancellationToken)
    {
        var text = await git.ShowFileAsync(sha, path, limits.FileBytes, cancellationToken).ConfigureAwait(false);
        if (!text.IsSuccess)
        {
            return text.Error.Code == ErrorCode.ProcessOutputTooLarge
                ? Result<SortedSet<int>?>.Success(null)
                : Result<SortedSet<int>?>.Failure(text.Error);
        }

        // Bytes git wrote that are not UTF-8 decode to U+FFFD, which takes three bytes: the text sent to ast-grep is checked too.
        if (Encoding.UTF8.GetByteCount(text.Value) > limits.FileBytes)
        {
            return Result<SortedSet<int>?>.Success(null);
        }

        var hits = await engine.RunOnSnippetAsync([rule], text.Value, cancellationToken).ConfigureAwait(false);
        return hits.IsSuccess
            ? Result<SortedSet<int>?>.Success(new SortedSet<int>(hits.Value.Select(hit => hit.Line)))
            : Result<SortedSet<int>?>.Failure(hits.Error);
    }

    // The hunk whose old lines include `line`, if any.
    private static LineChange? ChangedRange(FileLineChanges file, int line) =>
        file.Changes.FirstOrDefault(change => change.OldCount > 0 && line >= change.OldStart && line < change.OldStart + change.OldCount);

    // How far an unchanged line moves: by the lines added or removed above it. A hunk that only adds lines puts them after
    // its OldStart.
    private static int Shift(FileLineChanges file, int line) => file.Changes
        .Where(change => change.OldCount > 0 ? change.OldStart + change.OldCount - 1 < line : change.OldStart < line)
        .Sum(change => change.NewCount - change.OldCount);

    [LoggerMessage(EventId = 120, Level = LogLevel.Warning, Message = "backtest: commit {Sha} was skipped: its diff is larger than {Limit} bytes")]
    private static partial void CommitSkipped(ILogger logger, string sha, int limit);

    // A hit being followed: where it was added, and the line it is on now.
    private sealed record FollowedHit(string Commit, string File, int OriginLine, int Line)
    {
        public PastCatch CaughtBy(string sha) => new(Commit, sha, File, OriginLine);
    }
}

/// <summary>The past catches found, and the commits and file versions skipped as too large.</summary>
internal sealed record PastCatches(IReadOnlyList<PastCatch> Catches, int SkippedCommits, int SkippedFiles);
