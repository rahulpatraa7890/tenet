using Tenet.Core.Domain;

namespace Tenet.Core.Capture;

/// <summary>Text the AI wrote to the user, and the model that wrote it (<see cref="ModelName.Unknown"/> when not recorded).</summary>
public sealed record AiMessageEvent(DateTimeOffset Timestamp, string Model, string Text) : TranscriptEvent(Timestamp)
{
    /// <inheritdoc />
    public override EventKind Kind => EventKind.AiMessage;
}
