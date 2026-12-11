namespace Tenet.Core.Corrections;

/// <summary>
/// What one clustering run did (SPEC.md §7.4; DECISIONS P2-31). <c>Refused</c> corrections stay unclustered for the
/// next run; any refused one makes <c>tenet learn</c> report the run as failed (exit 1). <c>BudgetUsedUp</c> is a clean
/// stop (R-LLM-6).
/// </summary>
/// <param name="Clustered">Corrections that joined a cluster or started one.</param>
/// <param name="Proposed">Clusters that became proposed in this run.</param>
/// <param name="Refused">Corrections skipped because C2's output failed validation three times.</param>
/// <param name="BudgetUsedUp">True when the run stopped because <c>llm.call_budget</c> was reached.</param>
public sealed record ClusteringRun(int Clustered, int Proposed, int Refused, bool BudgetUsedUp);
