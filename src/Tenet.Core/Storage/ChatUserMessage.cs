namespace Tenet.Core.Storage;

/// <summary>
/// A user message not yet judged for chat corrections (SPEC.md §7.3): its <c>events</c> row and key, time, and its
/// redacted text (the <c>text</c> of its payload).
/// </summary>
public sealed record ChatUserMessage(long EventId, string SessionId, long LineOffset, int Seq, DateTimeOffset Timestamp, string Text);
