using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// A violation to record (SPEC.md §7.8 step 4; ARCHITECTURE.md §5). Free text is redacted (R-SEC-1); <c>RuleId</c> (a
/// slug), <c>SessionId</c> (null outside a session) and <c>ContentHash</c> (the SHA-256 of the hit's line text, trailing
/// whitespace trimmed, LF; DECISIONS W4-d) are plain keys the store checks by format. <c>Status</c> is open, or
/// suppressed with the suppression's <c>Reason</c>; only a suppressed violation carries a reason. <c>Mode</c> is the
/// rule's effective mode and is never off. <c>Line</c> is 1-based and not part of the key. <c>Occurrence</c> is the
/// 0-based index of <c>ContentHash</c> among the rule's hits in the file, in line order (DECISIONS T4.3-1).
/// </summary>
public sealed record NewViolation(
    string RuleId,
    RuleMode Mode,
    Redacted<string> Model,
    AiTool? Tool,
    ViolationSource Source,
    string? SessionId,
    Redacted<string> File,
    int Line,
    string ContentHash,
    int Occurrence,
    DateTimeOffset Timestamp,
    ViolationStatus Status,
    Redacted<string>? Reason);
