namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Whether a name can be a rule file's <c>approved_by</c> (SPEC.md §5.3, §7.7; DECISIONS P3-9 (c)): one line of 1 to 200
/// characters with no control, format, private-use or lone surrogate character, exactly as the rule file loader checks it.
/// </summary>
public static class ApprovedByName
{
    /// <summary>True when <paramref name="name"/> can be written as <c>approved_by</c>.</summary>
    public static bool IsValid(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return RuleTextRules.OneLine(RuleFileLimits.MaxName)(name) is null;
    }
}
