namespace Tenet.Core.Capture;

/// <summary>
/// What one parse produced: the events in transcript order, the lines skipped, and the byte offset just after the last
/// complete line read, where the next parse starts (SPEC.md §7.1 steps 4 and 7). <c>NewestMainThreadModel</c> is the
/// model named on the newest main-thread AI line read, skipping sub-agent lines and lines without a model, or null
/// when no line read names one (SPEC.md §7.9 step 3).
/// </summary>
public sealed record TranscriptParseResult(
    IReadOnlyList<TranscriptEvent> Events,
    IReadOnlyList<TranscriptWarning> Warnings,
    long NextOffset,
    string? NewestMainThreadModel);
