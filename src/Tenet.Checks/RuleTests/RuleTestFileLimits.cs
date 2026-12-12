namespace Tenet.Checks.RuleTests;

/// <summary>Every limit of a rule test file, in one place (SPEC.md §5.4; DECISIONS P3-3 a).</summary>
internal static class RuleTestFileLimits
{
    /// <summary>Largest test file read; a bigger one is not loaded (R-SEC-16).</summary>
    public const int MaxFileBytes = 256 * 1024;

    /// <summary>Largest case, in bytes of UTF-8.</summary>
    public const int MaxCaseBytes = 64 * 1024;

    /// <summary>Most cases in <c>valid</c> and in <c>invalid</c>, each.</summary>
    public const int MaxCases = 100;

    /// <summary>Fewest cases in <c>invalid</c>: a rule test must show code the rule hits.</summary>
    public const int MinInvalidCases = 1;

    /// <summary>Most test files in <c>.tenet/rules/tests</c>; with more, no test file loads.</summary>
    public const int MaxTestFiles = 500;

    /// <summary>Most entries of any kind listed in <c>.tenet/rules/tests</c>; with more, no test file loads.</summary>
    public const int MaxFolderEntries = 5_000;
}
