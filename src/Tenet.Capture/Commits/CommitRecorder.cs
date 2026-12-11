using Microsoft.Extensions.Logging;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Capture.Commits;

/// <summary>
/// Records git commits (SPEC.md §7.1 commits): sha, patch id, time, author, message and files, read through the
/// hardened <see cref="IGitClient"/> and redacted before storage. A commit whose patch id is already stored is not
/// recorded again, so an amended or rebased commit counts once.
/// </summary>
public sealed partial class CommitRecorder
{
    /// <summary>The most commits plain <c>tenet sync</c> walks back from HEAD (owner decision 2026-11-26).</summary>
    public const int SyncLimit = 500;

    private const string Head = "HEAD";

    // The walk asks git for 1 commit, then 10 times more each round, up to the limit: the usual case (HEAD already
    // stored) costs one commit's patch id, and a long walk at most about twice the commits it records.
    private const int WalkGrowth = 10;

    private static readonly Error NoCommit = new(ErrorCode.GitFailed, "git log found no commit at HEAD; nothing was recorded.");

    private readonly IGitClient git;
    private readonly IRedactor redactor;
    private readonly ICommitStore commits;
    private readonly ILogger<CommitRecorder> logger;

    /// <summary>Creates a recorder that reads commits with <paramref name="git"/> and stores them in <paramref name="commits"/>.</summary>
    public CommitRecorder(IGitClient git, IRedactor redactor, ICommitStore commits, ILogger<CommitRecorder> logger)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(logger);
        this.git = git;
        this.redactor = redactor;
        this.commits = commits;
        this.logger = logger;
    }

    /// <summary>
    /// Records the commit at HEAD, as the post-commit hook does: true when stored, false when its sha or patch id is
    /// already stored. Fails with the git error, or with KeyFormatInvalid or DatabaseBusy from the store.
    /// </summary>
    public async Task<Result<bool>> RecordHeadAsync(CancellationToken cancellationToken)
    {
        var log = await git.LogAsync(Head, 1, cancellationToken).ConfigureAwait(false);
        if (!log.IsSuccess)
        {
            var noCommit = await NoCommitYetAsync(log.Error, cancellationToken).ConfigureAwait(false);
            return noCommit.IsSuccess ? Result<bool>.Success(false) : Result<bool>.Failure(noCommit.Error);
        }

        return log.Value is [var head, ..]
            ? await commits.AddAsync(Redact(head), cancellationToken).ConfigureAwait(false)
            : Result<bool>.Failure(NoCommit);
    }

    /// <summary>
    /// Plain <c>tenet sync</c> (SPEC.md §7.1, owner decision 2026-11-26): walks back from HEAD, newest first, to the first
    /// commit whose sha is already stored, at most <see cref="SyncLimit"/> commits (logged when reached); with no commit
    /// stored yet, HEAD only. The commits found are recorded oldest first, as post-commit would have recorded them, so an
    /// original wins over a cherry-picked copy. Returns how many were stored. Fails with the git or store error.
    /// </summary>
    public async Task<Result<int>> RecordSinceStoredAsync(CancellationToken cancellationToken)
    {
        var stored = await commits.GetCountAsync(cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result<int>.Failure(stored.Error);
        }

        var found = stored.Value == 0
            ? await git.LogAsync(Head, 1, cancellationToken).ConfigureAwait(false)
            : await WalkToFirstStoredAsync(cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            var noCommit = await NoCommitYetAsync(found.Error, cancellationToken).ConfigureAwait(false);
            return noCommit.IsSuccess ? Result<int>.Success(0) : Result<int>.Failure(noCommit.Error);
        }

        return await RecordOldestFirstAsync(found.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>tenet sync --history</c> (SPEC.md §7.18, owner decision P2-12 (c)): records the commits reachable from HEAD that
    /// were committed after <paramref name="since"/>, oldest first, as post-commit would have recorded them; one already
    /// stored is not recorded again. A repository with no commit has nothing to record. Returns how many were stored.
    /// Fails with the git or store error.
    /// </summary>
    public async Task<Result<int>> RecordSinceAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var found = await git.LogAsync(Head, since, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            var noCommit = await NoCommitYetAsync(found.Error, cancellationToken).ConfigureAwait(false);
            return noCommit.IsSuccess ? Result<int>.Success(0) : Result<int>.Failure(noCommit.Error);
        }

        return await RecordOldestFirstAsync(found.Value, cancellationToken).ConfigureAwait(false);
    }

    // git lists commits newest first; recording them oldest first lets an original win over a cherry-picked copy.
    private async Task<Result<int>> RecordOldestFirstAsync(IReadOnlyList<Commit> found, CancellationToken cancellationToken)
    {
        var recorded = 0;
        foreach (var commit in found.Reverse())
        {
            var added = await commits.AddAsync(Redact(commit), cancellationToken).ConfigureAwait(false);
            if (!added.IsSuccess)
            {
                return Result<int>.Failure(added.Error);
            }

            recorded += added.Value ? 1 : 0;
        }

        return Result<int>.Success(recorded);
    }

    /// <summary>The commits from HEAD down to (not including) the first stored one, newest first.</summary>
    private async Task<Result<IReadOnlyList<Commit>>> WalkToFirstStoredAsync(CancellationToken cancellationToken)
    {
        var wanted = 1;
        while (true)
        {
            var log = await git.LogAsync(Head, wanted, cancellationToken).ConfigureAwait(false);
            if (!log.IsSuccess)
            {
                return log;
            }

            for (var index = 0; index < log.Value.Count; index++)
            {
                var known = await commits.GetAsync(log.Value[index].Sha, cancellationToken).ConfigureAwait(false);
                if (!known.IsSuccess)
                {
                    return Result<IReadOnlyList<Commit>>.Failure(known.Error);
                }

                if (known.Value is not null)
                {
                    return Result<IReadOnlyList<Commit>>.Success([.. log.Value.Take(index)]);
                }
            }

            // The history ended before a stored commit, or the walk reached its limit: record what was found.
            if (log.Value.Count < wanted || wanted == SyncLimit)
            {
                if (log.Value.Count == SyncLimit)
                {
                    SyncLimitReached(logger, SyncLimit);
                }

                return log;
            }

            wanted = Math.Min(wanted * WalkGrowth, SyncLimit);
        }
    }

    /// <summary>
    /// After a failed log: success when the repository has no commit yet, which has nothing to record (SPEC.md §7.1,
    /// owner decision 2026-11-26); otherwise the log's own <paramref name="logError"/>. HEAD is checked only after a
    /// failure, so a normal call runs no extra git process.
    /// </summary>
    private async Task<Result> NoCommitYetAsync(Error logError, CancellationToken cancellationToken)
    {
        var head = await git.HasHeadCommitAsync(cancellationToken).ConfigureAwait(false);
        return head.IsSuccess && !head.Value ? Result.Success() : Result.Failure(logError);
    }

    // SPEC.md §7.1: a commit whose patch is over git's output limit has no patch id; the log says so when it is recorded.
    private NewCommit Redact(Commit commit)
    {
        if (commit.PatchTooLarge)
        {
            PatchTooLarge(logger, commit.Sha);
        }

        return new(
            commit.Sha,
            commit.PatchId,
            commit.Timestamp,
            redactor.Redact(commit.Author),
            redactor.Redact(commit.Message),
            [.. commit.Files.Select(redactor.Redact)]);
    }

    [LoggerMessage(EventId = 10, Level = LogLevel.Warning,
        Message = "tenet sync walked back {Limit} commits from HEAD without finding one already recorded, and recorded only those; older commits are read by tenet sync --history.")]
    private static partial void SyncLimitReached(ILogger logger, int limit);

    [LoggerMessage(EventId = 11, Level = LogLevel.Warning,
        Message = "Commit {Sha} has a patch over the 64 MiB git output limit, so it is recorded without a patch id and is told apart from its copies by its sha only.")]
    private static partial void PatchTooLarge(ILogger logger, string sha);
}
