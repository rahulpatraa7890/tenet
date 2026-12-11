using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// The rule part of a candidate to store (ARCHITECTURE.md §5; DECISIONS P3-4 a, g): free text, globs, the ast-grep rule
/// object (JSON text, the tree of <c>RuleCheck</c>) and the fix are redacted, and callers validate the redacted values,
/// so the stored rule is the validated one. <c>RuleId</c> is a slug and <c>Language</c> a canonical ast-grep name, both
/// checked by the store. <c>FixRejectedReason</c> is set only when a fix was dropped (SPEC.md §7.19 step 2).
/// </summary>
public sealed record NewCandidateRule(
    string RuleId,
    Redacted<string> Summary,
    Redacted<string> Rationale,
    string Language,
    IReadOnlyList<Redacted<string>> Files,
    Redacted<string> CheckBody,
    Redacted<string>? Fix,
    Redacted<string>? FixRejectedReason,
    Redacted<string> Message);
