using Microsoft.Extensions.Logging;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Capture.Ingest;

/// <summary>
/// Ingests the new complete lines of a session's transcript (SPEC.md §7.1 steps 3 to 7; FR-1, FR-2, FR-3) as a pipeline
/// (R-PAT-6): parse from the stored read offset, redact every event (R-SEC-1), then store the events, AI edits and the
/// new read offset in one transaction. The transcript is opened read-only (R-SEC-5) and is read outside any
/// transaction (SPEC.md §5.7). A missing transcript or a skipped line is a warning, never an error (R-ERR-2).
/// </summary>
public sealed class TranscriptIngest
{
    private readonly ITranscriptParser parser;
    private readonly IRedactor redactor;
    private readonly ISessionStore sessions;
    private readonly ICaptureBatchStore batches;
    private readonly ILogger<TranscriptIngest> logger;

    /// <summary>Creates the pipeline for the transcripts <paramref name="parser"/> reads.</summary>
    public TranscriptIngest(
        ITranscriptParser parser,
        IRedactor redactor,
        ISessionStore sessions,
        ICaptureBatchStore batches,
        ILogger<TranscriptIngest> logger)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(logger);
        this.parser = parser;
        this.redactor = redactor;
        this.sessions = sessions;
        this.batches = batches;
        this.logger = logger;
    }

    /// <summary>
    /// Reads the stored session <paramref name="sessionId"/>'s transcript from its read offset and stores what is new.
    /// File paths of edits are made relative to <paramref name="repoRoot"/>. Fails only with DatabaseBusy or
    /// KeyFormatInvalid; a hook then fails open (SPEC.md §4).
    /// </summary>
    public async Task<Result<IngestOutcome>> IngestAsync(string repoRoot, string sessionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(sessionId);

        var found = await sessions.GetAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Result<IngestOutcome>.Failure(found.Error);
        }

        if (found.Value is not { } session)
        {
            return Result<IngestOutcome>.Success(IngestOutcome.SessionNotStored);
        }

        var parsed = await ParseNewLinesAsync(session, cancellationToken).ConfigureAwait(false);
        if (parsed is null)
        {
            IngestLog.TranscriptMissing(logger, session.Id);
            return Result<IngestOutcome>.Success(IngestOutcome.TranscriptMissing);
        }

        foreach (var warning in parsed.Warnings)
        {
            IngestLog.LineSkipped(logger, warning.LineOffset, session.Id, warning.Reason);
        }

        if (parsed.NextOffset == session.ReadOffset)
        {
            return Result<IngestOutcome>.Success(IngestOutcome.NothingNew);
        }

        var batch = CaptureBatchBuilder.Build(redactor, repoRoot, session.Id, session.ReadOffset, parsed);
        var saved = await batches.SaveAsync(batch, cancellationToken).ConfigureAwait(false);
        return saved.IsSuccess
            ? Result<IngestOutcome>.Success(saved.Value ? IngestOutcome.Stored : IngestOutcome.AlreadyIngested)
            : Result<IngestOutcome>.Failure(saved.Error);
    }

    /// <summary>The parse from the session's read offset, or null when there is no transcript to read.</summary>
    private async Task<TranscriptParseResult?> ParseNewLinesAsync(Session session, CancellationToken cancellationToken)
    {
        if (session.TranscriptPath is not { } path || OpenReadOnly(path) is not { } transcript)
        {
            return null;
        }

        await using (transcript.ConfigureAwait(false))
        {
            var offset = session.ReadOffset;
            if (offset > transcript.Length)
            {
                // SPEC.md §7.1 step 4: the transcript was replaced. Lines already stored are skipped by their key.
                IngestLog.TranscriptReplaced(logger, session.Id, offset, transcript.Length);
                offset = 0;
            }

            return await parser.ParseAsync(transcript, offset, cancellationToken).ConfigureAwait(false);
        }
    }

    // The AI tool keeps writing the transcript and may delete or replace it, so every kind of sharing is allowed.
    private static FileStream? OpenReadOnly(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
