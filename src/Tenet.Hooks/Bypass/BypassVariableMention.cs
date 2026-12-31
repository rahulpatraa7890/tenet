namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds <c>TENET_BYPASS</c> in a shell command line (SPEC.md §7.16, DECISIONS W4-d): the agent may not set the
/// developer's escape hatch itself. The rule is simple and denies an ambiguous shape: the text, with quotes
/// (<c>'</c>, <c>"</c>), backslashes, PowerShell backticks and escaped line ends removed, contains the name in any letter
/// case. So a command that only reads or searches for the name is found too; a name built at run time is not. The text
/// is only read (R-SEC-9).
/// </summary>
internal static class BypassVariableMention
{
    private const string Name = "TENET_BYPASS";

    /// <summary>True when <paramref name="commandLine"/> mentions <c>TENET_BYPASS</c>.</summary>
    public static bool IsIn(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        return ShellText.Unescaped(commandLine).Contains(Name, StringComparison.OrdinalIgnoreCase);
    }
}
