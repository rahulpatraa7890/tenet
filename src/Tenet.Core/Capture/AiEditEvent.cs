using Tenet.Core.Domain;

namespace Tenet.Core.Capture;

/// <summary>
/// An AI edit: a tool call that wrote <paramref name="WrittenText"/> into <paramref name="FilePath"/> (FR-2).
/// <paramref name="ReplacedText"/> is the text the edit replaced, or null when the whole file was written.
/// </summary>
public sealed record AiEditEvent(
    DateTimeOffset Timestamp,
    string Model,
    string ToolName,
    string FilePath,
    string? ReplacedText,
    string WrittenText) : TranscriptEvent(Timestamp)
{
    /// <inheritdoc />
    public override EventKind Kind => EventKind.Edit;
}
