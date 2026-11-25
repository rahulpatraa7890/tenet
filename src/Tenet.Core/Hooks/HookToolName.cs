namespace Tenet.Core.Hooks;

/// <summary>The <c>&lt;tool&gt;</c> words of <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> (SPEC.md §3.1; public contract, R-VER-2).</summary>
public static class HookToolName
{
    /// <summary>Claude Code hooks.</summary>
    public const string ClaudeCode = "claude-code";

    /// <summary>git hooks.</summary>
    public const string Git = "git";
}
