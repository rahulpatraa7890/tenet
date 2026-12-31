namespace Tenet.Core.Init;

/// <summary>
/// The fixed list of things <c>tenet init</c> may create and records in <c>.tenet/installed.yml</c> (SPEC.md §7.11,
/// owner decision T1.15-j). Each maps to one fixed path; the file never holds a path.
/// </summary>
public enum InstalledItem
{
    /// <summary><c>.claude/settings.json</c>.</summary>
    ClaudeSettingsFile,

    /// <summary>The <c>.claude</c> folder.</summary>
    ClaudeFolder,

    /// <summary>The pre-commit script in git's hooks folder.</summary>
    GitPreCommit,

    /// <summary>The post-commit script in git's hooks folder.</summary>
    GitPostCommit,

    /// <summary><c>.husky/pre-commit</c>.</summary>
    HuskyPreCommit,

    /// <summary><c>.husky/post-commit</c>.</summary>
    HuskyPostCommit,

    /// <summary>The <c>hooks</c> object of <c>.claude/settings.json</c> (T1.17-i).</summary>
    ClaudeHooksObject,

    /// <summary>The <c>SessionStart</c> list of <c>.claude/settings.json</c>.</summary>
    ClaudeSessionStartList,

    /// <summary>The <c>PostModelSwitch</c> list of <c>.claude/settings.json</c>.</summary>
    ClaudePostModelSwitchList,

    /// <summary>The <c>PreToolUse</c> list of <c>.claude/settings.json</c>.</summary>
    ClaudePreToolUseList,

    /// <summary>The <c>PostToolUse</c> list of <c>.claude/settings.json</c>.</summary>
    ClaudePostToolUseList,

    /// <summary>The <c>Stop</c> list of <c>.claude/settings.json</c>.</summary>
    ClaudeStopList,
}
