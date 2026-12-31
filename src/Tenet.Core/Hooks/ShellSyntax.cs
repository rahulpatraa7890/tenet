namespace Tenet.Core.Hooks;

/// <summary>Whose rules a shell command's text follows, so the bypass guard reads it as that shell does (SPEC.md §7.16).</summary>
public enum ShellSyntax
{
    /// <summary>A POSIX shell or bash (Claude Code's <c>Bash</c> tool).</summary>
    Posix,

    /// <summary>PowerShell (Claude Code's <c>PowerShell</c> tool).</summary>
    PowerShell,
}
