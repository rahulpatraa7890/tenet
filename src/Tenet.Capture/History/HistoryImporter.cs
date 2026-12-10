using Tenet.Capture.Commits;
using Tenet.Capture.Sync;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Capture.History;

/// <summary>
/// <see cref="IHistoryImporter"/> for <c>tenet sync --history</c> (SPEC.md §7.18, FR-23): registers each transcript of
/// the repository that no session holds yet and reads it from offset 0 with the capture rules of §7.1, storing its AI
/// edits as history (owner decision P2-12a); a session already stored is left to the normal sync, which keeps it live.
/// Then it records the commits of the last <c>learning.history_days</c> days. Everything is redacted before storage
/// (R-SEC-1); no network is used.
/// </summary>
public sealed class HistoryImporter : IHistoryImporter
{
    private readonly ISessionStore sessions;
    private readonly SessionReader reader;
    private readonly HistoryTranscripts transcripts;
    private readonly CommitRecorder commits;
    private readonly IRedactor redactor;
    private readonly IClock clock;
    private readonly int historyDays;

    /// <summary>Creates an importer that reads commits of the last <paramref name="historyDays"/> days (SPEC.md §5.2).</summary>
    public HistoryImporter(
        ISessionStore sessions,
        SessionReader reader,
        HistoryTranscripts transcripts,
        CommitRecorder commits,
        IRedactor redactor,
        IClock clock,
        int historyDays)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(transcripts);
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThan(historyDays, 1);
        this.sessions = sessions;
        this.reader = reader;
        this.transcripts = transcripts;
        this.commits = commits;
        this.redactor = redactor;
        this.clock = clock;
        this.historyDays = historyDays;
    }

    /// <inheritdoc />
    public async Task<Result<HistoryReport>> ImportAsync(string repoRoot, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var imported = 0;
        foreach (var transcript in transcripts.Find(repoRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await ImportTranscriptAsync(repoRoot, transcript, cancellationToken).ConfigureAwait(false);
            if (!read.IsSuccess)
            {
                return Result<HistoryReport>.Failure(read.Error);
            }

            imported += read.Value ? 1 : 0;
        }

        // P2-12 (c): an absolute instant from IClock, never one of git's relative dates.
        var recorded = await commits.RecordSinceAsync(clock.UtcNow.AddDays(-historyDays), cancellationToken).ConfigureAwait(false);
        return recorded.IsSuccess
            ? Result<HistoryReport>.Success(new HistoryReport(imported, recorded.Value))
            : Result<HistoryReport>.Failure(recorded.Error);
    }

    // True when the transcript became a new session and was read. The session is stored ended, starting at the
    // transcript's first timestamp or else now, never later than now (P2-12b), and marked ended now, before its lines are
    // read, so it never starts after it ended.
    private async Task<Result<bool>> ImportTranscriptAsync(string repoRoot, HistoryTranscript transcript, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var added = await sessions.AddAsync(
            new NewSession(
                transcript.SessionId, AiTool.ClaudeCode, redactor.Redact(ModelName.Unknown), transcript.Path, StartedAt(transcript.FirstTimestamp, now)),
            cancellationToken).ConfigureAwait(false);
        if (!added.IsSuccess || !added.Value)
        {
            return added;
        }

        var ended = await sessions.UpdateStateAsync(transcript.SessionId, null, SessionStatus.Ended, now, cancellationToken).ConfigureAwait(false);
        if (!ended.IsSuccess)
        {
            return Result<bool>.Failure(ended.Error);
        }

        var session = await sessions.GetAsync(transcript.SessionId, cancellationToken).ConfigureAwait(false);
        if (!session.IsSuccess)
        {
            return Result<bool>.Failure(session.Error);
        }

        if (session.Value is not { } stored)
        {
            return Result<bool>.Success(false);
        }

        var read = await reader.ReadAsync(repoRoot, stored, AiEditSource.History, cancellationToken).ConfigureAwait(false);
        return read.IsSuccess ? Result<bool>.Success(true) : Result<bool>.Failure(read.Error);
    }

    private static DateTimeOffset StartedAt(DateTimeOffset? firstTimestamp, DateTimeOffset now) =>
        firstTimestamp is { } first && first < now ? first : now;
}
