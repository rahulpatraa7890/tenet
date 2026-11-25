using Tenet.Core.Domain;

namespace Tenet.Core.Capture;

/// <summary>A message the user typed. Tool results that the AI tool records under the user's name are not user messages.</summary>
public sealed record UserMessageEvent(DateTimeOffset Timestamp, string Text) : TranscriptEvent(Timestamp)
{
    /// <inheritdoc />
    public override EventKind Kind => EventKind.UserMessage;
}
