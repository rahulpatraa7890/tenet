using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// The edited fields of a rule candidate (SPEC.md §7.7; DECISIONS P3-9 (b)): redacted, and validated as redacted, so the
/// stored rule is the validated one (DECISIONS P3-4 g). <c>CheckBody</c> is the ast-grep rule object as JSON text.
/// </summary>
public sealed record CandidateRuleUpdate(
    Redacted<string> Summary,
    Redacted<string> Rationale,
    IReadOnlyList<Redacted<string>> Files,
    Redacted<string> CheckBody,
    Redacted<string> Message);
