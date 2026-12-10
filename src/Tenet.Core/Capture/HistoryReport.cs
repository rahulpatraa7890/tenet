namespace Tenet.Core.Capture;

/// <summary>
/// What one history import stored: how many transcripts it imported as new sessions, and how many commits of the history
/// window it recorded.
/// </summary>
public sealed record HistoryReport(int SessionsImported, int CommitsRecorded);
