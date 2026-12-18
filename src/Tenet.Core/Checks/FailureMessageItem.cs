using Tenet.Core.Redaction;

namespace Tenet.Core.Checks;

/// <summary>
/// One violation to show in a failure message (SPEC.md §4.3; DECISIONS T4.4-a): its id (for <c>tenet wrong</c>), the
/// rule id, the repo-relative file, the 1-based line and the rule's <c>message</c>. File and message are redacted first (R-SEC-1).
/// <c>Fix</c> is the hit's concrete replacement when the rule has a <c>check.fix</c>, redacted (SPEC.md §7.19 step 4;
/// DECISIONS W4-f T4.15-2); the renderer escapes and cuts it, so a caller passes it whole. Null when there is no fix.
/// </summary>
public sealed record FailureMessageItem(long ViolationId, string RuleId, Redacted<string> File, int Line, Redacted<string> Message, Redacted<string>? Fix = null);
