namespace Tenet.Agent.Backtests;

/// <summary>
/// The read limits of a backtest (R-SEC-16; SPEC.md §7.6, §7.13; DECISIONS P3-6 (c), (f)): the history listing in all, read
/// in pages of <see cref="HistoryPage"/> commits; one commit's diff; one file version.
/// </summary>
public sealed record BacktestLimits(int HistoryBytes, int HistoryPage, int DiffBytes, int FileBytes)
{
    /// <summary>16 MiB of history listing in pages of 1,000 commits, 16 MiB per commit diff and 1 MiB per file version.</summary>
    public static BacktestLimits Default { get; } = new(16 * 1024 * 1024, 1000, 16 * 1024 * 1024, 1024 * 1024);
}
