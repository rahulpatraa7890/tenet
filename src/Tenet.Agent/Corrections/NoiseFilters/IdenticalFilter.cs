using Tenet.Core.Corrections;

namespace Tenet.Agent.Corrections.NoiseFilters;

/// <summary>Drops a hunk whose committed lines equal the AI's lines (SPEC.md §7.2).</summary>
public sealed class IdenticalFilter : INoiseFilter
{
    /// <inheritdoc/>
    public bool Drops(CandidateHunk hunk) => hunk.CommittedLines.SequenceEqual(hunk.AiLines, StringComparer.Ordinal);
}
