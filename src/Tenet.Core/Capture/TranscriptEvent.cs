using Tenet.Core.Domain;

namespace Tenet.Core.Capture;

/// <summary>
/// One event as a parser reads it from a transcript, before redaction and storage (SPEC.md §1, §7.1 step 5).
/// File paths are exactly as the transcript wrote them; ingest makes them repo-relative (R-CODE-10).
/// </summary>
public abstract record TranscriptEvent(DateTimeOffset Timestamp)
{
    /// <summary>The stored kind of this event (<c>events.kind</c>).</summary>
    public abstract EventKind Kind { get; }
}
