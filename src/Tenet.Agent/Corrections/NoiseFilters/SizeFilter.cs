using Tenet.Core.Corrections;

namespace Tenet.Agent.Corrections.NoiseFilters;

/// <summary>
/// Drops a hunk larger than <c>learning.max_correction_lines</c>: a rewrite, not a rule-sized correction. A hunk's size
/// is the larger of its two sides (SPEC.md §7.2; DECISIONS P2-28).
/// </summary>
public sealed class SizeFilter : INoiseFilter
{
    private readonly int maxCorrectionLines;

    /// <summary>Creates the filter; <paramref name="maxCorrectionLines"/> is at least 1.</summary>
    public SizeFilter(int maxCorrectionLines)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCorrectionLines, 1);
        this.maxCorrectionLines = maxCorrectionLines;
    }

    /// <inheritdoc/>
    public bool Drops(CandidateHunk hunk) =>
        Math.Max(hunk.AiLines.Count, hunk.CommittedLines.Count) > maxCorrectionLines;
}
