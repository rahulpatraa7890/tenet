namespace Tenet.Core.Capture;

/// <summary>
/// The events of one transcript line and the byte position where that line starts in the whole transcript. Ingest
/// keys each event by that position and its place in <paramref name="Events"/>, so a re-read line is never stored
/// twice (ARCHITECTURE.md §5, SPEC.md §7.1 step 4).
/// </summary>
public sealed record TranscriptLineEvents(long LineOffset, IReadOnlyList<TranscriptEvent> Events);
