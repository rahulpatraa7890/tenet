using Tenet.Core.Hooks;

namespace Tenet.Cli.Init;

/// <summary>One Claude Code hook entry that <c>tenet init</c> writes (SPEC.md §3.1).</summary>
/// <param name="Event">Claude Code's event name, for example <c>PostToolUse</c>.</param>
/// <param name="Matcher">The tool-name matcher, or null for an event that has none.</param>
/// <param name="HookEvent">The <c>&lt;event&gt;</c> word of <c>tenet hook claude-code &lt;event&gt;</c>.</param>
internal sealed record ClaudeCodeHookEntry(string Event, string? Matcher, string HookEvent)
{
    /// <summary>
    /// The entries for the events this build of Tenet handles. PreToolUse (<c>pre-tool-use</c>, matcher <c>Bash</c>)
    /// is added by T4.7 with the bypass guard, and widened to <c>Bash|Edit|Write</c> by T4.16; writing it before Tenet
    /// handles it would make every shell command show a hook error.
    /// </summary>
    public static IReadOnlyList<ClaudeCodeHookEntry> All { get; } =
    [
        new("SessionStart", null, "session-start"),
        new("PostModelSwitch", null, "model-switch"),
        new("PostToolUse", "Edit|Write", "post-tool-use"),
        new("Stop", null, "stop"),
    ];

    /// <summary>The fixed command, <c>tenet hook claude-code &lt;event&gt;</c>.</summary>
    public string Command => HookCommand.For(HookToolName.ClaudeCode, HookEvent);
}
