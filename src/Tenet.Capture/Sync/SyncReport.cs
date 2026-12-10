using Tenet.Core.Capture;

namespace Tenet.Capture.Sync;

/// <summary>What one sync stored: how many sessions had new transcript lines, and how many commits were recorded.</summary>
public sealed record SyncReport(int SessionsRead, int CommitsRecorded)
{
    /// <summary>What the history import stored, for <c>tenet sync --history</c> (SPEC.md §7.18); null for a plain sync.</summary>
    public HistoryReport? History { get; init; }
}
