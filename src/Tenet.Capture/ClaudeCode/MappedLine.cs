using Tenet.Core.Capture;

namespace Tenet.Capture.ClaudeCode;

/// <summary>
/// What one transcript line maps to: its events, or why it was skipped, and the model it names when it is a main-thread
/// AI line with a model (SPEC.md §7.9 step 3).
/// </summary>
internal sealed record MappedLine(IReadOnlyList<TranscriptEvent> Events, TranscriptWarningReason? SkipReason, string? MainThreadModel = null)
{
    public static MappedLine Malformed { get; } = new([], TranscriptWarningReason.MalformedLine);

    public static MappedLine UnknownKind { get; } = new([], TranscriptWarningReason.UnknownLineKind);

    public static MappedLine Nothing { get; } = new([], null);

    public static MappedLine Of(IReadOnlyList<TranscriptEvent> events) => new(events, null);
}
