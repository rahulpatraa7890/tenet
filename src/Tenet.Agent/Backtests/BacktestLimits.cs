namespace Tenet.Agent.Backtests;

/// <summary>
/// The read limits of a backtest (R-SEC-16; SPEC.md §7.6, §7.13; DECISIONS P3-6 (c), (f), (t)): the history listing in
/// all, read in pages of <see cref="HistoryPage"/> commits; one commit's diff; one file version; one page of the index
/// listing; and the most tracked files listed for the current hits.
/// </summary>
public sealed record BacktestLimits(int HistoryBytes, int HistoryPage, int DiffBytes, int FileBytes, int IndexPageBytes, int MaxTrackedFiles)
{
    /// <summary>
    /// 16 MiB of history listing in pages of 1,000 commits, 16 MiB per commit diff, 1 MiB per file version, 1 MiB per page
    /// of the index listing (the limit of SPEC.md §7.13) and 200,000 tracked files.
    /// </summary>
    public static BacktestLimits Default { get; } = new(16 * 1024 * 1024, 1000, 16 * 1024 * 1024, 1024 * 1024, 1024 * 1024, 200_000);
}
