using System.Text.Json.Serialization;

namespace Tenet.Core.Backtests;

/// <summary>
/// The evidence of one backtest (SPEC.md §7.6, FR-8; DECISIONS P3-6 (j)): what was scanned, the past catches and the
/// current hits. Built by <see cref="Create"/>, which lists at most <see cref="MaxPastCatches"/> and
/// <see cref="MaxCurrentHits"/> and caps the counts at <see cref="MaxCount"/>; stored as JSON by
/// <see cref="BacktestEvidenceJson"/>.
/// </summary>
public sealed record BacktestEvidence(
    int CommitsScanned,
    int WindowLimit,
    bool HistoryLimitReached,
    int SkippedCommits,
    int SkippedFiles,
    int PastCatchCount,
    IReadOnlyList<PastCatch> PastCatches,
    bool PastCatchesTruncated,
    int CurrentHitCount,
    IReadOnlyList<CurrentHit> CurrentHits,
    bool CurrentHitsTruncated)
{
    /// <summary>The most past catches listed.</summary>
    public const int MaxPastCatches = 100;

    /// <summary>The most current hits listed.</summary>
    public const int MaxCurrentHits = 1000;

    /// <summary>The highest count stored, as in a rule file's <c>backtest</c> (SPEC.md §5.3).</summary>
    public const int MaxCount = 1_000_000;

    /// <summary>The version of the evidence JSON.</summary>
    [JsonPropertyOrder(-1)]
    public int Version => 1;

    /// <summary>
    /// True when not every tracked file could be listed (over 200,000, or a page still over its limit), so current hits may
    /// be missing (DECISIONS P3-6 (t)); the hits found are kept.
    /// </summary>
    public bool CurrentHitsIncomplete { get; init; }

    /// <summary>The evidence of <paramref name="window"/> with all its past catches and current hits, in order.</summary>
    public static BacktestEvidence Create(BacktestWindow window, IReadOnlyList<PastCatch> pastCatches, IReadOnlyList<CurrentHit> currentHits)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(pastCatches);
        ArgumentNullException.ThrowIfNull(currentHits);
        return new BacktestEvidence(
            window.CommitsScanned,
            window.WindowLimit,
            window.HistoryLimitReached,
            window.SkippedCommits,
            window.SkippedFiles,
            Math.Min(pastCatches.Count, MaxCount),
            [.. pastCatches.Take(MaxPastCatches)],
            pastCatches.Count > MaxPastCatches,
            Math.Min(currentHits.Count, MaxCount),
            [.. currentHits.Take(MaxCurrentHits)],
            currentHits.Count > MaxCurrentHits);
    }
}

/// <summary>
/// What a backtest scanned (SPEC.md §7.6): the window commits read, the window's limit (<c>learning.backtest_commits</c>),
/// whether the history listing reached its limit first, and the commits and file versions skipped as too large.
/// </summary>
public sealed record BacktestWindow(int CommitsScanned, int WindowLimit, bool HistoryLimitReached, int SkippedCommits, int SkippedFiles);

/// <summary>
/// A past catch: the hit on <paramref name="Line"/> of <paramref name="File"/> as <paramref name="Commit"/> added it, which
/// <paramref name="FixedBy"/> changed or removed. Commits are full shas.
/// </summary>
public sealed record PastCatch(string Commit, string FixedBy, string File, int Line);

/// <summary>A hit in the working tree's tracked files, with its C5 label or null (SPEC.md §7.6).</summary>
public sealed record CurrentHit(string File, int Line, HitLabel? Label);

/// <summary>C5's label of a current hit: whether it is likely a real break of the rule, and why (SPEC.md §9).</summary>
public sealed record HitLabel(bool LikelyReal, string Reason);
