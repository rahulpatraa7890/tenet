namespace Tenet.Core.Hooks;

/// <summary>
/// The only command strings Tenet writes into a hook config or git hook (SPEC.md §7.11, §7.13; R-SEC-15), and the
/// marker on every line it writes into a script or YAML file. Both are public contract (R-VER-2).
/// </summary>
public static class HookCommand
{
    /// <summary>Ends every line Tenet writes into a git hook script or a YAML hook config, so a second run, <c>doctor</c> and <c>uninstall</c> find it.</summary>
    public const string Marker = "# tenet";

    /// <summary>The timeout, in seconds, of every tool hook entry Tenet writes (SPEC.md §3.1).</summary>
    public const int TimeoutSeconds = 2;

    /// <summary>The fixed command <c>tenet hook &lt;tool&gt; &lt;event&gt;</c>.</summary>
    public static string For(string tool, string hookEvent) => $"tenet hook {tool} {hookEvent}";

    /// <summary>What follows the command in a hook script whose failure must stop git (pre-commit): R-SEC-15 allows only this.</summary>
    public const string ExitOnFailure = " || exit $?";

    /// <summary>
    /// The line Tenet writes into a git hook script: the command, <see cref="ExitOnFailure"/> when
    /// <paramref name="stopsOnFailure"/>, then <see cref="Marker"/> (SPEC.md §7.11).
    /// </summary>
    public static string ScriptLine(string tool, string hookEvent, bool stopsOnFailure) =>
        $"{For(tool, hookEvent)}{(stopsOnFailure ? ExitOnFailure : "")} {Marker}";
}
