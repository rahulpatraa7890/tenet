namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds a variable that skips hooks in a shell command line (SPEC.md §7.16, DECISIONS T4.7-1), in the text read as for
/// <c>TENET_BYPASS</c> and in any letter case: <c>HUSKY=0</c> (husky's switch; the whole word <c>HUSKY</c>, optional
/// spaces, <c>=</c>, optional spaces and the whole word <c>0</c>), or <c>GIT_CONFIG</c> together with
/// <c>core.hooksPath</c> (the <c>GIT_CONFIG_*</c> variables set the key without <c>-c</c>). A command that only mentions
/// them is found too. The text is only read (R-SEC-9).
/// </summary>
internal static class HookSkippingVariable
{
    /// <summary>True when <paramref name="commandLine"/> sets <c>HUSKY=0</c> or <c>core.hooksPath</c> through <c>GIT_CONFIG_*</c>.</summary>
    public static bool IsIn(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);

        var text = ShellText.Unescaped(commandLine);
        return SetsHuskyOff(text)
            || (text.Contains("GIT_CONFIG", StringComparison.OrdinalIgnoreCase)
                && text.Contains("core.hooksPath", StringComparison.OrdinalIgnoreCase));
    }

    private static bool SetsHuskyOff(string text)
    {
        foreach (var end in ShellText.WholeWordEnds(text, "HUSKY"))
        {
            var equalsAt = ShellText.SkipSpaces(text, end);
            if (equalsAt < text.Length && text[equalsAt] == '='
                && ShellText.IsWholeWordAt(text, ShellText.SkipSpaces(text, equalsAt + 1), "0"))
            {
                return true;
            }
        }

        return false;
    }
}
