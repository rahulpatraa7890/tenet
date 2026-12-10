using Microsoft.Extensions.Logging;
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
    private readonly ILogger<HistoryImporter> logger;

    /// <summary>Creates an importer that reads commits of the last <paramref name="historyDays"/> days (SPEC.md §5.2).</summary>
    public HistoryImporter(
        ISessionStore sessions,
        SessionReader reader,
        HistoryTranscripts transcripts,
        CommitRecorder commits,
        IRedactor redactor,
        IClock clock,
        int historyDays,
        ILogger<HistoryImporter> logger)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(transcripts);
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThan(historyDays, 1);
        ArgumentNullException.ThrowIfNull(logger);
        this.sessions = sessions;
        this.reader = reader;
        this.transcripts = transcripts;
        this.commits = commits;
        this.redactor = redactor;
        this.clock = clock;
        this.historyDays = historyDays;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<HistoryReport>> ImportAsync(string repoRoot, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var imported = 0;
        foreach (var path in transcripts.Find(repoRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await ImportTranscriptAsync(repoRoot, path, cancellationToken).ConfigureAwait(false);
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

    // True when the transcript became a new session and was read. Claude Code names a transcript after its session id.
    private async Task<Result<bool>> ImportTranscriptAsync(string repoRoot, string path, CancellationToken cancellationToken)
    {
        var sessionId = Path.GetFileNameWithoutExtension(path);
        var added = await sessions.AddAsync(
            new NewSession(sessionId, AiTool.ClaudeCode, redactor.Redact(ModelName.Unknown), path, clock.UtcNow),
            cancellationToken).ConfigureAwait(false);
        if (!added.IsSuccess)
        {
            if (added.Error.Code != ErrorCode.KeyFormatInvalid)
            {
                return Result<bool>.Failure(added.Error);
            }

            HistoryLog.NotASessionId(logger);
            return Result<bool>.Success(false);
        }

        if (!added.Value)
        {
            return Result<bool>.Success(false);
        }

        var session = await sessions.GetAsync(sessionId, cancellationToken).ConfigureAwait(false);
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
}
