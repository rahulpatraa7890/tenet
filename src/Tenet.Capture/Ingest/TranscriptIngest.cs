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
    /// Edits inside <paramref name="repoRoot"/> are stored with a repo-relative path; edits outside it only as a tool
    /// call without the path (SPEC.md §7.1 step 6). Fails only with DatabaseBusy or KeyFormatInvalid; a hook then
    /// fails open (SPEC.md §4). The report names the newest main-thread model of the lines stored (SPEC.md §7.9 step 3).
    /// </summary>
    public async Task<Result<IngestReport>> IngestAsync(string repoRoot, string sessionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(sessionId);

        var found = await sessions.GetAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Result<IngestReport>.Failure(found.Error);
        }

        if (found.Value is not { } session)
        {
            return Report(IngestOutcome.SessionNotStored);
        }

        var parsed = await ParseNewLinesAsync(session, cancellationToken).ConfigureAwait(false);
        if (parsed is null)
        {
            return await NoteMissingAsync(session.Id, cancellationToken).ConfigureAwait(false);
        }

        foreach (var warning in parsed.Warnings)
        {
            IngestLog.LineSkipped(logger, warning.LineOffset, session.Id, warning.Reason);
        }

        if (parsed.NextOffset == session.ReadOffset)
        {
            return Report(IngestOutcome.NothingNew);
        }

        // When another hook of this session saved first, this batch is dropped whole (compare-and-set on read_offset).
        // Any lines it read beyond the other hook's offset are not lost: the next call reads them from that offset.
        var batch = CaptureBatchBuilder.Build(redactor, repoRoot, session.Id, session.ReadOffset, parsed);
        var saved = await batches.SaveAsync(batch, cancellationToken).ConfigureAwait(false);
        // Only lines this call stored name the model (SPEC.md §7.9 step 3); the hook that stored them first resolves it.
        if (!saved.IsSuccess)
        {
            return Result<IngestReport>.Failure(saved.Error);
        }

        return saved.Value
            ? Result<IngestReport>.Success(new IngestReport(IngestOutcome.Stored, parsed.NewestMainThreadModel) { More = parsed.ReachedLimit })
            : Report(IngestOutcome.AlreadyIngested);
    }

    private static Result<IngestReport> Report(IngestOutcome outcome) => Result<IngestReport>.Success(new IngestReport(outcome, null));

    // SPEC.md §7.1 step 3: logged once per session. The store tells only the first caller that it noted it.
    private async Task<Result<IngestReport>> NoteMissingAsync(string sessionId, CancellationToken cancellationToken)
    {
        var firstTime = await sessions.NoteTranscriptMissingAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!firstTime.IsSuccess)
        {
            return Result<IngestReport>.Failure(firstTime.Error);
        }

        if (firstTime.Value)
        {
            IngestLog.TranscriptMissing(logger, sessionId);
        }

        return Report(IngestOutcome.TranscriptMissing);
    }

    /// <summary>The parse from the session's read offset, or null when there is no transcript to read.</summary>
    private async Task<TranscriptParseResult?> ParseNewLinesAsync(Session session, CancellationToken cancellationToken)
    {
        if (session.TranscriptPath is not { } path)
        {
            return null;
        }

        // A FIFO or device reports a length of 0, and opening one for reading can wait for a writer (owner decision Q7,
        // 2026-12-08): a transcript that reports no content is not opened; there is nothing in it to read. After lines
        // were read it was replaced (step 4), so the offset goes back to 0.
        if (ReportsNoContent(path))
        {
            if (session.ReadOffset > 0)
            {
                IngestLog.TranscriptReplaced(logger, session.Id, session.ReadOffset, 0);
            }

            return new TranscriptParseResult([], [], 0, null);
        }

        if (OpenReadOnly(path) is not { } transcript)
        {
            return null;
        }

        await using (transcript.ConfigureAwait(false))
        {
            // SPEC.md §7.1 step 3: a stream that cannot seek is not a regular file, so it counts as a missing transcript.
            if (!transcript.CanSeek)
            {
                return null;
            }

            var offset = session.ReadOffset;
            if (offset > transcript.Length)
            {
                // SPEC.md §7.1 step 4: the transcript was replaced. Lines already stored are skipped by their key. Only a
                // replacement shorter than the offset is noticed; one as long or longer is read on from the offset.
                IngestLog.TranscriptReplaced(logger, session.Id, offset, transcript.Length);
                offset = 0;
            }

            return await parser.ParseAsync(transcript, offset, cancellationToken).ConfigureAwait(false);
        }
    }

    // The length is the one of the file a link points to: on Windows a link reports its own length, which is 0.
    private static bool ReportsNoContent(string path)
    {
        try
        {
            var file = new FileInfo(path);
            var measured = file.LinkTarget is null ? file : file.ResolveLinkTarget(returnFinalTarget: true);
            return measured is FileInfo { Exists: true, Length: 0 };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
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
