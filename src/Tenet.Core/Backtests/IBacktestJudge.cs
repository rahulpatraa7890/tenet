using Tenet.Core.Results;

namespace Tenet.Core.Backtests;

/// <summary>
/// Labels the first current hits of a backtest with call C5 (SPEC.md §6, §7.6, §9; DECISIONS P3-6 (h), (o)): only inside
/// <c>tenet learn</c>. Labels never change the counts.
/// </summary>
public interface IBacktestJudge
{
    /// <summary>
    /// <paramref name="evidence"/> with its first current hits labelled for the rule summarised by
    /// <paramref name="summary"/>. A used-up call budget stops labelling and is not a failure; a timeout or a failed
    /// request is.
    /// </summary>
    Task<Result<BacktestEvidence>> LabelAsync(BacktestEvidence evidence, string summary, CancellationToken cancellationToken);
}
