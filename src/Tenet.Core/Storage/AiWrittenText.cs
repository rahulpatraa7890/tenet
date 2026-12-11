namespace Tenet.Core.Storage;

/// <summary>The redacted text one AI edit wrote, with the edit's id (SPEC.md §7.2 <c>AiAuthoredFilter</c>).</summary>
public sealed record AiWrittenText(long AiEditId, string Text);
