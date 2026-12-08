using Microsoft.Extensions.Logging;
using Tenet.Capture.Commits;
using Tenet.Capture.Ingest;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Capture.Sync;

/// <summary>
/// Plain <c>tenet sync</c> (SPEC.md §2; no hook runs it, §3.1): reads the unread transcript lines of every stored
/// session (§7.1), then records the commits made since the last one recorded. Transcripts come first, so a git failure
/// loses no transcript lines. A stored transcript path is data from the database, which a repository could have planted,
/// so only one under the Claude Code projects folder is reopened (§7.1, defence in depth).
/// </summary>
public sealed class RepositorySync
{
    private readonly ISessionStore sessions;
    private readonly TranscriptIngest ingest;
    private readonly CommitRecorder commits;
    private readonly IRedactor redactor;
    private readonly IClock clock;
    private readonly IClaudeHome claudeHome;
    private readonly ILogger<RepositorySync> logger;

    /// <summary>
    /// Creates a sync over the given stores and capture steps; it reopens stored transcripts only under the projects folder
    /// of <paramref name="claudeHome"/>.
    /// </summary>
    public RepositorySync(
        ISessionStore sessions,
        TranscriptIngest ingest,
        CommitRecorder commits,
        IRedactor redactor,
        IClock clock,
        IClaudeHome claudeHome,
        ILogger<RepositorySync> logger)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(ingest);
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(claudeHome);
        ArgumentNullException.ThrowIfNull(logger);
        this.sessions = sessions;
        this.ingest = ingest;
        this.commits = commits;
        this.redactor = redactor;
        this.clock = clock;
        this.claudeHome = claudeHome;
        this.logger = logger;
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
            // The store lists only sessions with a transcript path; one without has nothing to read and nothing to report.
            if (session.TranscriptPath is not { } path)
            {
                continue;
            }

            if (!TranscriptLocation.IsUnderProjects(claudeHome.Folder, path))
            {
                SyncLog.TranscriptOutsideProjects(logger, session.Id);
                continue;
            }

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

    // SPEC.md §7.1 step 4: batches of at most the per-call limit, each stored on its own, until the end of the transcript.
    // SPEC.md §7.9 step 3: a model named on the lines read overrides the stored one; the session's status is kept.
    private async Task<Result<bool>> ReadSessionAsync(string repoRoot, Session session, CancellationToken cancellationToken)
    {
        var stored = false;
        while (true)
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

            stored |= report.Value.Outcome == IngestOutcome.Stored;
            if (!report.Value.More)
            {
                return Result<bool>.Success(stored);
            }
        }
    }
}
