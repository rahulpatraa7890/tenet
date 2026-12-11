using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Which user messages chat corrections have judged (SPEC.md §7.3 "Bookkeeping"; DECISIONS P2-30; R-PAT-4).</summary>
public interface IChatScanStore
{
    /// <summary>
    /// The sessions with at least one user message not yet judged (<c>events.chat_scanned_at</c> is NULL), each once, by
    /// the oldest such message; fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<string>>> ListSessionsWithUnjudgedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The user messages of <paramref name="sessionId"/> not yet judged, in transcript order (line offset, then seq); a
    /// payload with no readable text gives empty text. Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<ChatUserMessage>>> ListUnjudgedAsync(string sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Every AI edit of <paramref name="sessionId"/>, in transcript order, with what its edit event recorded; an edit
    /// whose event is missing or not valid JSON is left out. Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<SessionAiEdit>>> ListAiEditsAsync(string sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the user message with event id <paramref name="eventId"/> judged at <paramref name="judgedAt"/>; true when
    /// a user message not yet judged was marked. Fails with DatabaseBusy.
    /// </summary>
    Task<Result<bool>> MarkJudgedAsync(long eventId, DateTimeOffset judgedAt, CancellationToken cancellationToken);
}
