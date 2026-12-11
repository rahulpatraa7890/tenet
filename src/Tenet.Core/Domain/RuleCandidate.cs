namespace Tenet.Core.Domain;

/// <summary>
/// A proposed rule with its check and backtest evidence, waiting for approval (SPEC.md §1; ARCHITECTURE.md §5;
/// DECISIONS P3-4). Text values are stored redacted. <c>ClusterId</c> is set only for a learned candidate, whose
/// examples are its cluster's corrections, so its <c>Examples</c> is empty; <c>SourcePack</c> and <c>SourceRule</c> are
/// set only for an imported one. <c>CheckBody</c> is the ast-grep rule object as JSON text and <c>BacktestJson</c> the
/// backtest evidence (SPEC.md §7.6).
/// </summary>
public sealed record RuleCandidate(
    long Id,
    RuleCandidateOrigin Origin,
    long? ClusterId,
    string RuleId,
    string Summary,
    string Rationale,
    string Language,
    IReadOnlyList<string> Files,
    string CheckKind,
    string CheckBody,
    string? Fix,
    string? FixRejectedReason,
    string Message,
    IReadOnlyList<CandidateExample> Examples,
    string? SourcePack,
    string? SourceRule,
    string BacktestJson,
    RuleCandidateStatus Status);
