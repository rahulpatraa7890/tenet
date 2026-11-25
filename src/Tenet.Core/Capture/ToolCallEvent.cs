using Tenet.Core.Domain;

namespace Tenet.Core.Capture;

/// <summary>A tool call by the AI that is not an edit, with the tool's input as the transcript recorded it (JSON).</summary>
public sealed record ToolCallEvent(DateTimeOffset Timestamp, string Model, string ToolName, string InputJson)
    : TranscriptEvent(Timestamp)
{
    /// <inheritdoc />
    public override EventKind Kind => EventKind.ToolCall;
}
