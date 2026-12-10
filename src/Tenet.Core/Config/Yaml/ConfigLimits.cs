namespace Tenet.Core.Config.Yaml;

/// <summary>
/// Every limit the config loaders enforce, in one place. The repo config comes from an untrusted repository, so its
/// values are bounded: it must not be able to crash Tenet, switch off the hook time budget or make learning run
/// without end. These values are provisional, pending the owner's approval; SPEC.md §5.2 does not state them yet.
/// </summary>
internal static class ConfigLimits
{
    /// <summary>Largest config file read; a bigger one is refused before it is parsed.</summary>
    public const int MaxFileBytes = 64 * 1024;

    /// <summary>Deepest mapping or sequence nesting, the root mapping being level 1; deeper input is refused before it is parsed.</summary>
    public const int MaxNestingDepth = 32;

    public const int MinClusterThreshold = 2;
    public const int MaxClusterThreshold = 100;

    public const int MinBacktestCommits = 1;
    public const int MaxBacktestCommits = 10_000;

    public const int MinGenerationAttempts = 1;
    public const int MaxGenerationAttempts = 10;

    public const int MinCorrectionLines = 1;
    public const int MaxCorrectionLines = 1_000;

    public const int MinHistoryDays = 1;
    public const int MaxHistoryDays = 365;

    public const int MinHealthWindowDays = 1;
    public const int MaxHealthWindowDays = 365;

    public const int MinHealthSample = 1;
    public const int MaxHealthSample = 10_000;

    /// <summary>The check time limit stays inside the 2 s hook budget (R-PERF-1); a repository cannot switch it off.</summary>
    public const int MinCheckTimeoutMs = 100;
    public const int MaxCheckTimeoutMs = 2_000;

    public const int MaxExtraPatterns = 100;
    public const int MaxExtraPatternLength = 1_000;

    /// <summary>Largest total of counted repetitions ({n}, {n,m}) in one extra pattern.</summary>
    public const int MaxPatternRepetitions = 1_000;

    public const int MinCallBudget = 1;
    public const int MaxCallBudget = 1_000;
}
