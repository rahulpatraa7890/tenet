using Tenet.Core.Corrections;

namespace Tenet.Agent.Corrections.NoiseFilters;

/// <summary>
/// Drops a hunk whose committed lines another AI edit wrote: they appear, in order and adjacent, in the written text of
/// an AI edit made before the commit that is not part of this region's chain. A pure deletion, or a run with no letter or
/// digit, is never dropped (SPEC.md §7.2; DECISIONS P2-4, P2-28).
/// </summary>
public sealed class AiAuthoredFilter : INoiseFilter
{
    /// <inheritdoc/>
    public bool Drops(CandidateHunk hunk) =>
        hunk.CommittedLines.Any(HasLetterOrDigit) &&
        hunk.OtherAiWrittenTexts.Any(text => ContainsRun(LineEndings.ToLf(text).Split('\n'), hunk.CommittedLines));

    // A run with no letter or digit (a blank line, `}`, `);`) is in almost every AI text, so it proves nothing
    // (DECISIONS P2-28 (e)).
    private static bool HasLetterOrDigit(string line) => line.Any(char.IsLetterOrDigit);

    private static bool ContainsRun(string[] lines, IReadOnlyList<string> run)
    {
        for (var start = 0; start + run.Count <= lines.Length; start++)
        {
            if (RunStartsAt(lines, start, run))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RunStartsAt(string[] lines, int start, IReadOnlyList<string> run)
    {
        for (var i = 0; i < run.Count; i++)
        {
            if (!string.Equals(lines[start + i], run[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
