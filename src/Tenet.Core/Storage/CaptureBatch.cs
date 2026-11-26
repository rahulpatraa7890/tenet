namespace Tenet.Core.Storage;

/// <summary>
/// One ingest batch of a session (SPEC.md §7.1 steps 6 and 7): the events and AI edits read from its transcript and the
/// offset reading stopped at. <c>ReadOffset</c> is the session's read offset the batch was read from; the batch is
/// saved only while the stored offset still has that value. Every record belongs to <c>SessionId</c>, a plain key the
/// store checks by format (SPEC.md §6); the records' free text is redacted (R-SEC-1).
/// </summary>
public sealed record CaptureBatch(
    string SessionId,
    long ReadOffset,
    long NextReadOffset,
    IReadOnlyList<NewEvent> Events,
    IReadOnlyList<NewAiEdit> AiEdits);
