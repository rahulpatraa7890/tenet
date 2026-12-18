namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds <c>tenet wrong</c>, <c>tenet rule mode</c>, <c>tenet review</c> or <c>tenet fix</c> in a shell command line
/// (SPEC.md §7.16, DECISIONS W4-f T4.6-1, T4.7-2): only a developer marks a false alarm, changes a rule's mode, reviews
/// candidates or applies fixes. Matched as the <c>TENET_BYPASS</c> rule is (DECISIONS W4-d T4.6 (4)): in the text read
/// as for <c>TENET_BYPASS</c>, and in it with backslashes kept (a Windows path), the whole word <c>tenet</c> (or
/// <c>tenet.exe</c>) followed by spaces and the whole verb, in any letter case. A command that only mentions one is
/// found too. The text is only read (R-SEC-9).
/// </summary>
internal static class DeveloperOnlyCommand
{
    private static readonly string[] Verbs = ["wrong", "review", "fix"];

    /// <summary>True when <paramref name="commandLine"/> runs or mentions a developer-only <c>tenet</c> verb.</summary>
    public static bool IsIn(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        return HasVerb(ShellText.Unescaped(commandLine)) || HasVerb(ShellText.Unescaped(commandLine, keepBackslashes: true));
    }

    private static bool HasVerb(string text)
    {
        foreach (var end in ShellText.WholeWordEnds(text, "tenet"))
        {
            var afterName = ShellText.IsWholeWordAt(text, end, ".exe") ? end + ".exe".Length : end;
            var verbAt = ShellText.SkipSpaces(text, afterName);
            if (verbAt == afterName)
            {
                continue;
            }

            if (Verbs.Any(verb => ShellText.IsWholeWordAt(text, verbAt, verb)))
            {
                return true;
            }

            if (ShellText.IsWholeWordAt(text, verbAt, "rule"))
            {
                var afterRule = verbAt + "rule".Length;
                var modeAt = ShellText.SkipSpaces(text, afterRule);
                if (modeAt > afterRule && ShellText.IsWholeWordAt(text, modeAt, "mode"))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
