using Tenet.Core.Results;

namespace Tenet.Agent.Learning;

/// <summary>What one learn run did (SPEC.md §9 "Run order and output"; DECISIONS P2-32).</summary>
/// <param name="Outcome">How the run ended.</param>
/// <param name="TookLease">True when the run held the lease, so it ends with the cost line.</param>
/// <param name="SilentFound">Silent corrections newly stored.</param>
/// <param name="ChatFound">Chat corrections newly stored.</param>
/// <param name="Clustered">Corrections that joined or started a cluster.</param>
/// <param name="Proposed">Clusters that became proposed.</param>
/// <param name="Refused">Corrections left unclustered because C2's output failed validation three times.</param>
/// <param name="CandidatesProposed">Rule candidates stored as proposed (SPEC.md §9 "Rule generation in learn"; DECISIONS P3-7).</param>
/// <param name="NotExpressible">Clusters closed as <c>not_expressible</c>.</param>
/// <param name="Failure">Why the run stopped, when <paramref name="Outcome"/> is <see cref="LearnOutcome.Failed"/>.</param>
/// <param name="Usage">The LLM usage of the run.</param>
public sealed record LearnRun(
    LearnOutcome Outcome,
    bool TookLease,
    int SilentFound,
    int ChatFound,
    int Clustered,
    int Proposed,
    int Refused,
    int CandidatesProposed,
    int NotExpressible,
    Error? Failure,
    LlmUsageTotals Usage);
