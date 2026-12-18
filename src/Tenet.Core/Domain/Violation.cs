namespace Tenet.Core.Domain;

/// <summary>
/// A hit recorded at an enforcement point (SPEC.md §1). Unique per rule, file, session, source, content hash and
/// occurrence (SPEC.md §7.8 step 6; DECISIONS W4-d, T4.3-1); <c>Line</c> is the hit's latest position.
/// <c>Model</c> is <see cref="ModelName.Unknown"/> when it cannot be attributed. <c>Mode</c> is never
/// <see cref="RuleMode.Off"/>: rules in off mode are not run, so they record nothing (SPEC.md §4.1).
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
    int Occurrence,
    DateTimeOffset Timestamp,
    ViolationStatus Status,
    string? Reason);
