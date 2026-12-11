using Microsoft.Extensions.Logging;
using Tenet.Capture.Commits;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Capture.Sync;

/// <summary>
/// <c>tenet sync</c> (SPEC.md §2; no hook runs it, §3.1): reads the unread transcript lines of every stored session
/// (§7.1), then records the commits made since the last one recorded; with <c>--history</c> it then imports the
/// repository's existing transcripts and recent commits (§7.18). Transcripts come first, so a git failure loses no
/// transcript lines. A stored transcript path is data from the database, which a repository could have planted, so only
/// one under the Claude Code projects folder is reopened (§7.1, defence in depth).
/// </summary>
public sealed class RepositorySync
{
    private readonly ISessionStore sessions;
    private readonly SessionReader reader;
    private readonly CommitRecorder commits;
    private readonly IClaudeHome claudeHome;
    private readonly IHistoryImporter history;
    private readonly ILogger<RepositorySync> logger;

    /// <summary>
    /// Creates a sync over the given stores and capture steps; it reopens stored transcripts only under the projects folder
    /// of <paramref name="claudeHome"/>, and imports history with <paramref name="history"/>.
    /// </summary>
    public RepositorySync(
        ISessionStore sessions,
        SessionReader reader,
        CommitRecorder commits,
        IClaudeHome claudeHome,
        IHistoryImporter history,
        ILogger<RepositorySync> logger)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(claudeHome);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(logger);
        this.sessions = sessions;
        this.reader = reader;
        this.commits = commits;
        this.claudeHome = claudeHome;
        this.history = history;
        this.logger = logger;
    }

    /// <summary>Plain <c>tenet sync</c> of the repository at <paramref name="repoRoot"/>.</summary>
    public Task<Result<SyncReport>> RunAsync(string repoRoot, CancellationToken cancellationToken) =>
        RunAsync(repoRoot, withHistory: false, cancellationToken);

    /// <summary>
    /// Syncs the repository at <paramref name="repoRoot"/>, then, when <paramref name="withHistory"/>, imports its history
    /// (SPEC.md §7.18 step 1). Fails with DatabaseBusy, KeyFormatInvalid or the git error.
    /// </summary>
    public async Task<Result<SyncReport>> RunAsync(string repoRoot, bool withHistory, CancellationToken cancellationToken)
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

            var read = await reader.ReadAsync(repoRoot, session, AiEditSource.Live, cancellationToken).ConfigureAwait(false);
            if (!read.IsSuccess)
            {
                return Result<SyncReport>.Failure(read.Error);
            }

            sessionsRead += read.Value ? 1 : 0;
        }

        var recorded = await commits.RecordSinceStoredAsync(cancellationToken).ConfigureAwait(false);
        if (!recorded.IsSuccess)
        {
            return Result<SyncReport>.Failure(recorded.Error);
        }

        var report = new SyncReport(sessionsRead, recorded.Value);
        if (!withHistory)
        {
            return Result<SyncReport>.Success(report);
        }

        var imported = await history.ImportAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        return imported.IsSuccess
            ? Result<SyncReport>.Success(report with { History = imported.Value })
            : Result<SyncReport>.Failure(imported.Error);
    }
}
