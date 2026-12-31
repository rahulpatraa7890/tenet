namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds a variable that skips hooks in a shell command line (SPEC.md §7.16, DECISIONS T4.7-1, T4.7-5), in the text read
/// as for <c>TENET_BYPASS</c> and in any letter case: <c>HUSKY=0</c>, <c>LEFTHOOK=0</c> or <c>LEFTHOOK=false</c> (the
/// switches of two hook managers, T4.7-7; the whole word, an optional <c>}</c> as in PowerShell's <c>${env:HUSKY}</c>,
/// optional spaces, <c>=</c>, optional spaces and the whole value), or <c>GIT_CONFIG</c> together with
/// <c>core.hooksPath</c> (the <c>GIT_CONFIG_*</c> variables set the key without <c>-c</c>). A command that only mentions
/// them is found too. The text is only read (R-SEC-9).
/// </summary>
internal static class HookSkippingVariable
{
    private static readonly (string Name, string Value)[] Switches = [("HUSKY", "0"), ("LEFTHOOK", "0"), ("LEFTHOOK", "false")];

    /// <summary>True when <paramref name="commandLine"/> sets one of the switches, or <c>core.hooksPath</c> through <c>GIT_CONFIG_*</c>.</summary>
    public static bool IsIn(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);

        var text = ShellText.Unescaped(commandLine);
        return Array.Exists(Switches, setting => Sets(text, setting.Name, setting.Value))
            || (text.Contains("GIT_CONFIG", StringComparison.OrdinalIgnoreCase)
                && text.Contains("core.hooksPath", StringComparison.OrdinalIgnoreCase));
    }

    private static bool Sets(string text, string name, string value)
    {
        foreach (var end in ShellText.WholeWordEnds(text, name))
        {
            var nameEnd = end < text.Length && text[end] == '}' ? end + 1 : end;
            var equalsAt = ShellText.SkipSpaces(text, nameEnd);
            if (equalsAt < text.Length && text[equalsAt] == '='
                && ShellText.IsWholeWordAt(text, ShellText.SkipSpaces(text, equalsAt + 1), value))
            {
                return true;
            }
        }

        return false;
    }
}
