namespace Tenet.Core.Domain;

/// <summary>
/// Text the AI wrote into a file through a tool call (SPEC.md §1). <c>File</c> is repo-relative. <c>LineOffset</c> and
/// <c>Seq</c> place it in its transcript, as for <see cref="Event"/>.
/// </summary>
public sealed record AiEdit(
    long Id,
    string SessionId,
    long LineOffset,
    int Seq,
    string Model,
    string File,
    string? BeforeHash,
    string AfterText,
    DateTimeOffset Timestamp,
    AiEditSource Source);
