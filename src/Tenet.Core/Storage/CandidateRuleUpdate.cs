using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// The edited fields of a rule candidate and the backtest evidence of the edited rule (SPEC.md §7.7; DECISIONS P3-9 (b),
/// (v)): redacted, and validated as redacted, so the stored rule is the validated one (DECISIONS P3-4 g) and its evidence
/// is that rule's. <c>CheckBody</c> is the ast-grep rule object as JSON text; <c>BacktestJson</c> is version-1 evidence (§7.6).
/// <c>DroppedFixReason</c>, when set, drops the stored fix and becomes its <c>fix_rejected_reason</c> (an edit of the rule
/// or the globs, DECISIONS W4-e); when null, the fix and its reason stay as they are.
/// </summary>
public sealed record CandidateRuleUpdate(
    Redacted<string> Summary,
    Redacted<string> Rationale,
    IReadOnlyList<Redacted<string>> Files,
    Redacted<string> CheckBody,
    Redacted<string> Message,
    Redacted<string> BacktestJson,
    Redacted<string>? DroppedFixReason = null);
