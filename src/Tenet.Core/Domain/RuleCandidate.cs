namespace Tenet.Core.Domain;

/// <summary>A proposed rule with its check and backtest evidence, waiting for approval (SPEC.md §1).</summary>
public sealed record RuleCandidate(
    long Id,
    long ClusterId,
    string Summary,
    string CheckKind,
    string CheckBody,
    string BacktestJson,
    RuleCandidateStatus Status);
