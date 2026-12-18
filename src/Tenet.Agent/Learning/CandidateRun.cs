namespace Tenet.Agent.Learning;

/// <summary>What rule generation in one learn run did (SPEC.md §9 "Rule generation in learn"; DECISIONS P3-7).</summary>
/// <param name="Proposed">Candidates stored as proposed.</param>
/// <param name="NotExpressible">Clusters closed as <c>not_expressible</c>.</param>
/// <param name="BudgetUsedUp">True when the call budget stopped generation (a clean stop, R-LLM-6).</param>
public sealed record CandidateRun(int Proposed, int NotExpressible, bool BudgetUsedUp);
