namespace Tenet.Checks.RulePacks;

/// <summary>Every limit of a rule pack, in one place (SPEC.md §5.8; DECISIONS P3-13).</summary>
internal static class RulePackLimits
{
    /// <summary>Largest pack read or written; a bigger one is not read (R-SEC-16).</summary>
    public const int MaxFileBytes = 1024 * 1024;

    /// <summary>Deepest mapping or sequence nesting in the whole pack, the root mapping being level 1 (SPEC.md §5.2).</summary>
    public const int MaxNestingDepth = 32;

    /// <summary>Most rules in one pack (DECISIONS P3-13 (7)); with more, the pack is not read.</summary>
    public const int MaxRules = 500;

    /// <summary>The only pack version.</summary>
    public const string Version = "1";
}
