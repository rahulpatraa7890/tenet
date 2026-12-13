namespace Tenet.Core.Hooks;

/// <summary>The hook events Tenet handles (SPEC.md §3.1). Each adapter maps its tool's event words onto these.</summary>
public enum HookEvent
{
    /// <summary>An AI session started or resumed (Claude Code SessionStart).</summary>
    SessionStart,

    /// <summary>The session switched model (Claude Code PostModelSwitch).</summary>
    ModelSwitch,

    /// <summary>An AI tool call is about to run (Claude Code PreToolUse); the hook may deny it (SPEC.md §7.16).</summary>
    PreToolUse,

    /// <summary>An AI tool call finished (Claude Code PostToolUse).</summary>
    PostToolUse,

    /// <summary>The AI finished its turn (Claude Code Stop).</summary>
    Stop,

    /// <summary>git is about to make a commit.</summary>
    PreCommit,

    /// <summary>git made a commit.</summary>
    PostCommit,
}
