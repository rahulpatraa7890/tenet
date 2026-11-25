namespace Tenet.Core.Domain;

/// <summary>One conversation in one AI tool, and how far its transcript has been read (ARCHITECTURE.md §5).</summary>
public sealed record Session(
    string Id,
    AiTool Tool,
    string Model,
    string? TranscriptPath,
    long ReadOffset,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    SessionStatus Status);
