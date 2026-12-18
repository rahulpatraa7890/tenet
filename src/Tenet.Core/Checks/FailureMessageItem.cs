using Tenet.Core.Redaction;

namespace Tenet.Core.Checks;

/// <summary>
/// One violation to show in a failure message (SPEC.md §4.3; DECISIONS T4.4-a): its id (for <c>tenet wrong</c>), the
/// rule id, the repo-relative file, the 1-based line and the rule's <c>message</c>. File and message are redacted first (R-SEC-1).
/// </summary>
public sealed record FailureMessageItem(long ViolationId, string RuleId, Redacted<string> File, int Line, Redacted<string> Message);
