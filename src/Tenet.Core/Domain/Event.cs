namespace Tenet.Core.Domain;

/// <summary>
/// One normalised transcript item: user message, AI message, tool call or edit (SPEC.md §1). <c>LineOffset</c> and
/// <c>Seq</c> place it in its transcript: the byte position of its line and its item within that line.
/// </summary>
public sealed record Event(
    long Id,
    string SessionId,
    long LineOffset,
    int Seq,
    DateTimeOffset Timestamp,
    EventKind Kind,
    string? File,
    string PayloadJson);
