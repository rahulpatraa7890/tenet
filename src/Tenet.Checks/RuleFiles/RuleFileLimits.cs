namespace Tenet.Checks.RuleFiles;

/// <summary>Every limit of a rule file, in one place (SPEC.md §5.3; DECISIONS P3-1).</summary>
internal static class RuleFileLimits
{
    /// <summary>Largest rule file read; a bigger one is not loaded (R-SEC-16).</summary>
    public const int MaxFileBytes = 64 * 1024;

    /// <summary>Most rule files in <c>.tenet/rules</c>; with more, no rule loads.</summary>
    public const int MaxRuleFiles = 500;

    /// <summary>Most entries of any kind listed in <c>.tenet/rules</c>; with more, no rule loads (DECISIONS P3-1 p).</summary>
    public const int MaxFolderEntries = 5_000;

    /// <summary>Deepest mapping or sequence nesting, the root mapping being level 1.</summary>
    public const int MaxNestingDepth = 32;

    public const int MaxSummary = 200;
    public const int MaxRationale = 1_000;
    public const int MaxMessage = 500;
    public const int MaxFix = 2_000;

    /// <summary>Longest rule object of a generated candidate, in characters (DECISIONS P3-2 h, P3-5 c).</summary>
    public const int MaxRuleObjectLength = 12_000;
    public const int MaxName = 200;

    public const int MaxBacktestCount = 1_000_000;

    public const int MaxOrigins = 100;
    public const int MaxCommits = 100;

    public const int MaxGlobs = 50;
    public const int MaxGlobLength = 256;
}
