using Tenet.Core.Corrections;

namespace Tenet.Agent.Tests.Corrections.NoiseFilters;

/// <summary>Builds candidate hunks for the noise filter tests.</summary>
internal static class Hunks
{
    public static CandidateHunk Of(
        string[] aiLines,
        string[] committedLines,
        string file = "src/a.ts",
        string[]? otherAiWrittenTexts = null,
        bool patchAlreadyScanned = false) =>
        new(file, aiLines, committedLines, otherAiWrittenTexts ?? [], patchAlreadyScanned);
}
