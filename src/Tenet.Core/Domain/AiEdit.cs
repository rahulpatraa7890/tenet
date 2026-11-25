namespace Tenet.Core.Domain;

/// <summary>Text the AI wrote into a file through a tool call (SPEC.md §1). <c>File</c> is repo-relative.</summary>
public sealed record AiEdit(
    long Id,
    string SessionId,
    string Model,
    string File,
    string? BeforeHash,
    string AfterText,
    DateTimeOffset Timestamp,
    AiEditSource Source);
