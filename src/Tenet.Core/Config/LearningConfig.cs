namespace Tenet.Core.Config;

/// <summary>The <c>learning</c> section of the repo config (SPEC.md §5.2).</summary>
/// <param name="Auto">Start <c>tenet learn --detach</c> after Stop and post-commit.</param>
/// <param name="ClusterThreshold">Independent corrections needed before a rule is proposed (SPEC.md §7.4).</param>
/// <param name="BacktestCommits">How many past commits a backtest reads.</param>
/// <param name="MaxGenerationAttempts">Attempts to write a valid check for one cluster.</param>
/// <param name="MaxCorrectionLines">Larger hunks are rewrites, not rule-sized corrections.</param>
/// <param name="HistoryDays">How many days of commits <c>tenet sync --history</c> reads (SPEC.md §7.18).</param>
public sealed record LearningConfig(
    bool Auto,
    int ClusterThreshold,
    int BacktestCommits,
    int MaxGenerationAttempts,
    int MaxCorrectionLines,
    int HistoryDays);
