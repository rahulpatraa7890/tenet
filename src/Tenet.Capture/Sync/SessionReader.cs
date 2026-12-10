using Tenet.Capture.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Capture.Sync;

/// <summary>
/// Reads a stored session's transcript to its end, as <c>tenet sync</c> does for every session (SPEC.md §7.1 step 4):
/// batches of at most the per-call limit, each stored on its own. A model named on the lines read overrides the stored
/// one; the session's status is kept (SPEC.md §7.9 step 3).
/// </summary>
public sealed class SessionReader
{
    private readonly ISessionStore sessions;
    private readonly TranscriptIngest ingest;
    private readonly IRedactor redactor;
    private readonly IClock clock;

    /// <summary>Creates a reader that ingests with <paramref name="ingest"/> and stores the model in <paramref name="sessions"/>.</summary>
    public SessionReader(ISessionStore sessions, TranscriptIngest ingest, IRedactor redactor, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(ingest);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        this.sessions = sessions;
        this.ingest = ingest;
        this.redactor = redactor;
        this.clock = clock;
    }

    /// <summary>
    /// Reads <paramref name="session"/>'s transcript from its stored offset to the end, storing its AI edits with
    /// <paramref name="source"/>. True when anything new was stored. Fails with DatabaseBusy or KeyFormatInvalid.
    /// </summary>
    public async Task<Result<bool>> ReadAsync(string repoRoot, Session session, AiEditSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var stored = false;
        while (true)
        {
            var report = await ingest.IngestAsync(repoRoot, session.Id, source, cancellationToken).ConfigureAwait(false);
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
