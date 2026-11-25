namespace Tenet.Core.Domain;

/// <summary>
/// A hit recorded at an enforcement point (SPEC.md §1). Unique per rule, file, line, session and content hash.
/// <c>Model</c> is <see cref="ModelName.Unknown"/> when it cannot be attributed.
/// </summary>
public sealed record Violation(
    long Id,
    string RuleId,
    RuleMode Mode,
    string Model,
    AiTool? Tool,
    ViolationSource Source,
    string? SessionId,
    string File,
    int Line,
    string ContentHash,
    DateTimeOffset Timestamp,
    ViolationStatus Status,
    string? Reason);
