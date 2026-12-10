namespace Tenet.Capture.History;

/// <summary>
/// A transcript of the repository found by <see cref="HistoryTranscripts"/>: its full path, its session id (from its file
/// name, already checked) and its first timestamp, when it has one (SPEC.md §7.18, P2-12b).
/// </summary>
public sealed record HistoryTranscript(string Path, string SessionId, DateTimeOffset? FirstTimestamp);
