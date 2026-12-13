using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Core.Backtests;

/// <summary>
/// Backtests a rule's check on the repository's history and working tree (SPEC.md §6, §7.6, FR-8; DECISIONS P3-6). Makes
/// no LLM call. Fails with a git or check engine failure, or a timeout.
/// </summary>
public interface IBacktester
{
    /// <summary>The evidence of <paramref name="rule"/>, with no labels.</summary>
    Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken);
}
