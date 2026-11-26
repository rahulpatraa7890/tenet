using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Capture.Commits;

/// <summary>
/// Records a git commit (SPEC.md §7.1 commits): its sha, patch id, time, author, message and files, read through the
/// hardened <see cref="IGitClient"/> and redacted before storage. A commit whose patch id is already stored is not
/// recorded again, so an amended or rebased commit counts once.
/// </summary>
public sealed class CommitRecorder
{
    private const string Head = "HEAD";

    private static readonly Error NoCommit = new(ErrorCode.GitFailed, "git log found no commit at HEAD; nothing was recorded.");

    private readonly IGitClient git;
    private readonly IRedactor redactor;
    private readonly ICommitStore commits;

    /// <summary>Creates a recorder that reads commits with <paramref name="git"/> and stores them in <paramref name="commits"/>.</summary>
    public CommitRecorder(IGitClient git, IRedactor redactor, ICommitStore commits)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(commits);
        this.git = git;
        this.redactor = redactor;
        this.commits = commits;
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
            return Result<bool>.Failure(log.Error);
        }

        return log.Value is [var head, ..]
            ? await commits.AddAsync(Redact(head), cancellationToken).ConfigureAwait(false)
            : Result<bool>.Failure(NoCommit);
    }

    private NewCommit Redact(Commit commit) => new(
        commit.Sha,
        commit.PatchId,
        commit.Timestamp,
        redactor.Redact(commit.Author),
        redactor.Redact(commit.Message),
        [.. commit.Files.Select(redactor.Redact)]);
}
