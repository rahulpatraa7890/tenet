using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Agent.Review;

/// <summary>
/// One candidate as <c>tenet review</c> shows it (SPEC.md §7.7): the candidate, its corrections and examples, its backtest
/// evidence (null when it does not read as version-1 evidence), and its conflicts, or the problem that kept the conflict
/// check from running.
/// </summary>
public sealed record CandidateReview(
    RuleCandidate Candidate,
    IReadOnlyList<Correction> Corrections,
    CandidateExamples Examples,
    BacktestEvidence? Evidence,
    IReadOnlyList<RuleConflict> Conflicts,
    string? ConflictProblem);
