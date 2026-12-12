using Tenet.Core.Results;

namespace Tenet.Agent.Learning;

/// <summary>
/// The result of one <c>tenet learn --rule</c> run (SPEC.md §7.17; DECISIONS P3-11 m).
/// </summary>
/// <param name="Outcome">How the run ended.</param>
/// <param name="TookLease">True when the run took the learn lease, so it ends with the cost line.</param>
/// <param name="CandidateId">The stored candidate's id, when stored.</param>
/// <param name="RuleId">The stored candidate's rule id, when stored.</param>
/// <param name="Reason">Why no check could be written, for NotExpressible.</param>
/// <param name="Failure">The failure, for Failed.</param>
/// <param name="Usage">The run's LLM usage, for the cost line.</param>
public sealed record WordsRuleRun(
    WordsRuleOutcome Outcome, bool TookLease, long? CandidateId, string? RuleId, string? Reason, Error? Failure, LlmUsageTotals Usage);
