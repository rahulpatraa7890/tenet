namespace Tenet.Capture.Sync;

/// <summary>What one sync stored: how many sessions had new transcript lines, and how many commits were recorded.</summary>
public sealed record SyncReport(int SessionsRead, int CommitsRecorded);
