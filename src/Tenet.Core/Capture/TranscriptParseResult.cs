namespace Tenet.Core.Capture;

/// <summary>
/// What one parse produced: the lines that gave events, in transcript order, the lines skipped, and the byte offset
/// just after the last complete line read, where the next parse starts (SPEC.md §7.1 steps 4 and 7).
/// <c>NewestMainThreadModel</c> is the model named on the newest main-thread AI line read, skipping sub-agent lines,
/// lines without a model and <c>&lt;synthetic&gt;</c> lines, or null when no line read names one (SPEC.md §7.9 step 3).
/// </summary>
public sealed record TranscriptParseResult(
    IReadOnlyList<TranscriptLineEvents> Lines,
    IReadOnlyList<TranscriptWarning> Warnings,
    long NextOffset,
    string? NewestMainThreadModel)
{
    /// <summary>Every event of <see cref="Lines"/>, in transcript order.</summary>
    public IReadOnlyList<TranscriptEvent> Events { get; } = [.. Lines.SelectMany(line => line.Events)];

    /// <summary>
    /// True when the parse stopped at the per-call limit (SPEC.md §7.1 step 4), so the transcript may hold more complete
    /// lines after <see cref="NextOffset"/>.
    /// </summary>
    public bool ReachedLimit { get; init; }
}
