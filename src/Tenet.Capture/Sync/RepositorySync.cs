using Tenet.Capture.Commits;
using Tenet.Capture.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Capture.Sync;

/// <summary>
/// Plain <c>tenet sync</c> (SPEC.md §2), also run by the session-start hook within its budget (§3.1): reads the unread
/// transcript lines of every stored session (§7.1), then records the commits made since the last one recorded.
/// Transcripts come first, so a git failure loses no transcript lines.
/// </summary>
public sealed class RepositorySync
{
    private readonly ISessionStore sessions;
    private readonly TranscriptIngest ingest;
    private readonly CommitRecorder commits;
    private readonly IRedactor redactor;
    private readonly IClock clock;

    /// <summary>Creates a sync over the given stores and capture steps.</summary>
    public RepositorySync(ISessionStore sessions, TranscriptIngest ingest, CommitRecorder commits, IRedactor redactor, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(ingest);
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        this.sessions = sessions;
        this.ingest = ingest;
        this.commits = commits;
        this.redactor = redactor;
        this.clock = clock;
    }

    /// <summary>Syncs the repository at <paramref name="repoRoot"/>. Fails with DatabaseBusy, KeyFormatInvalid or the git error.</summary>
    public async Task<Result<SyncReport>> RunAsync(string repoRoot, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var stored = await sessions.ListWithTranscriptAsync(cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result<SyncReport>.Failure(stored.Error);
        }

        var sessionsRead = 0;
        foreach (var session in stored.Value)
        {
            var read = await ReadSessionAsync(repoRoot, session, cancellationToken).ConfigureAwait(false);
            if (!read.IsSuccess)
            {
                return Result<SyncReport>.Failure(read.Error);
            }

            sessionsRead += read.Value ? 1 : 0;
        }

        var recorded = await commits.RecordSinceStoredAsync(cancellationToken).ConfigureAwait(false);
        return recorded.IsSuccess
            ? Result<SyncReport>.Success(new SyncReport(sessionsRead, recorded.Value))
            : Result<SyncReport>.Failure(recorded.Error);
    }

    // SPEC.md §7.9 step 3: a model named on the lines read overrides the stored one; the session's status is kept.
    private async Task<Result<bool>> ReadSessionAsync(string repoRoot, Session session, CancellationToken cancellationToken)
    {
        var report = await ingest.IngestAsync(repoRoot, session.Id, cancellationToken).ConfigureAwait(false);
        if (!report.IsSuccess)
        {
            return Result<bool>.Failure(report.Error);
        }

        if (report.Value.NewestModel is { } model)
        {
            var updated = await sessions.UpdateStateAsync(
                session.Id, redactor.Redact(model), session.Status, session.EndedAt ?? clock.UtcNow, cancellationToken).ConfigureAwait(false);
            if (!updated.IsSuccess)
            {
                return Result<bool>.Failure(updated.Error);
            }
        }

        return Result<bool>.Success(report.Value.Outcome == IngestOutcome.Stored);
    }
}
