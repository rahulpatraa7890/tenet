using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>One Claude Code hook entry that <c>tenet init</c> writes (SPEC.md §3.1).</summary>
/// <param name="Event">Claude Code's event name, for example <c>PostToolUse</c>.</param>
/// <param name="Matcher">The tool-name matcher, or null for an event that has none.</param>
/// <param name="HookEvent">The <c>&lt;event&gt;</c> word of <c>tenet hook claude-code &lt;event&gt;</c>.</param>
/// <param name="List">The <c>.tenet/installed.yml</c> flag that says init created this event's list (T1.17-i).</param>
internal sealed record ClaudeCodeHookEntry(string Event, string? Matcher, string HookEvent, InstalledItem List)
{
    /// <summary>
    /// The entries for the events this build of Tenet handles. PreToolUse matches <c>Bash|PowerShell|Edit|Write</c>
    /// from the start: the shell tools for the bypass guard (SPEC.md §7.16, DECISIONS T4.7-3), the edit tools for the
    /// pre-edit warnings of T4.16, which until then return nothing (DECISIONS W4-f T4.16-2), so installs made before T4.16
    /// carry the same entry.
    /// </summary>
    public static IReadOnlyList<ClaudeCodeHookEntry> All { get; } =
    [
        new("SessionStart", null, "session-start", InstalledItem.ClaudeSessionStartList),
        new("PostModelSwitch", null, "model-switch", InstalledItem.ClaudePostModelSwitchList),
        new("PreToolUse", "Bash|PowerShell|Edit|Write", "pre-tool-use", InstalledItem.ClaudePreToolUseList),
        new("PostToolUse", "Edit|Write", "post-tool-use", InstalledItem.ClaudePostToolUseList),
        new("Stop", null, "stop", InstalledItem.ClaudeStopList),
    ];

    /// <summary>The fixed command, <c>tenet hook claude-code &lt;event&gt;</c>.</summary>
    public string Command => HookCommand.For(HookToolName.ClaudeCode, HookEvent);
}
