namespace Tenet.Hooks;

/// <summary>The one-line form of a fail-open warning (SPEC.md §4.2), shared by every adapter.</summary>
internal static class HookWarning
{
    /// <summary><paramref name="warning"/> on one line, line breaks turned into spaces, ending with a line feed.</summary>
    public static string OneLine(string warning)
    {
        ArgumentNullException.ThrowIfNull(warning);
        return warning.ReplaceLineEndings(" ").TrimEnd() + "\n";
    }
}
