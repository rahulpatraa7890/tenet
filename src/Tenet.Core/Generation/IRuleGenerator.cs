using Tenet.Core.Results;

namespace Tenet.Core.Generation;

/// <summary>
/// Turns a proposed cluster into a candidate check (SPEC.md §6, §7.5; FR-7; DECISIONS P3-5): the rule is inferred,
/// written and validated, with bounded retries; when no attempt passes, the cluster closes as <c>not_expressible</c>.
/// It stores no candidate and never approves a rule (AGENTS.md rule 12).
/// </summary>
public interface IRuleGenerator
{
    /// <summary>
    /// The generated rule of cluster <paramref name="clusterId"/>, or <see cref="RuleGeneration.NotExpressible"/> after the
    /// cluster was closed. Fails with TransitionNotAllowed for a cluster that is not stored or not proposed (nothing is
    /// sent), and stops with LlmBudgetUsedUp, Timeout, LlmRequestFailed, DatabaseBusy or a check-engine failure other than
    /// RuleInvalid, leaving the cluster proposed.
    /// </summary>
    Task<Result<RuleGeneration>> GenerateAsync(long clusterId, CancellationToken cancellationToken);
}
