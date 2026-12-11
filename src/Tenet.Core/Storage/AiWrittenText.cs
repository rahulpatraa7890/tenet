namespace Tenet.Core.Storage;

/// <summary>The redacted text one AI edit wrote, with the edit's id and time (SPEC.md §7.2 <c>AiAuthoredFilter</c>).</summary>
public sealed record AiWrittenText(long AiEditId, DateTimeOffset Timestamp, string Text);
