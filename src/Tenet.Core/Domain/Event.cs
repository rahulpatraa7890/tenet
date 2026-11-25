namespace Tenet.Core.Domain;

/// <summary>One normalised transcript item: user message, AI message, tool call or edit (SPEC.md §1).</summary>
public sealed record Event(
    long Id,
    string SessionId,
    DateTimeOffset Timestamp,
    EventKind Kind,
    string? File,
    string PayloadJson);
