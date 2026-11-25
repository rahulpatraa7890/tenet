namespace Tenet.Core.Capture;

/// <summary>
/// What one parse produced: the lines that gave events, in transcript order, the lines skipped, and the byte offset
/// just after the last complete line read, where the next parse starts (SPEC.md §7.1 steps 4 and 7).
/// </summary>
public sealed record TranscriptParseResult(
    IReadOnlyList<TranscriptLineEvents> Lines,
    IReadOnlyList<TranscriptWarning> Warnings,
    long NextOffset)
{
    /// <summary>Every event of <see cref="Lines"/>, in transcript order.</summary>
    public IReadOnlyList<TranscriptEvent> Events { get; } = [.. Lines.SelectMany(line => line.Events)];
}
