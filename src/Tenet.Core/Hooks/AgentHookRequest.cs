using Tenet.Core.Domain;

namespace Tenet.Core.Hooks;

/// <summary>A hook call from an AI tool, naming its session (SPEC.md §3.2, §7.1 step 1).</summary>
/// <param name="Event">The event that fired.</param>
/// <param name="WorkingDirectory">The session's working directory (<c>cwd</c>).</param>
/// <param name="Tool">The AI tool that called the hook.</param>
/// <param name="SessionId">The tool's id for the session.</param>
/// <param name="TranscriptPath">The session's transcript file as the tool gave it, or null when the payload has none.</param>
/// <param name="Model">The model the payload names (session start, model switch), or null when it names none (SPEC.md §7.9).</param>
/// <param name="Edit">
/// The file edit a post-tool-use call reports (SPEC.md §3.1: the <c>Edit</c> and <c>Write</c> tools), or null when the call
/// is not about an edit.
/// </param>
public sealed record AgentHookRequest(
    HookEvent Event,
    string WorkingDirectory,
    AiTool Tool,
    string SessionId,
    string? TranscriptPath,
    string? Model,
    HookEdit? Edit = null)
    : HookRequest(Event, WorkingDirectory)
{
    /// <summary>
    /// The shell command a tool call is about to run (Claude Code's <c>Bash</c> or <c>PowerShell</c> at PreToolUse), for the bypass guard
    /// (SPEC.md §7.16); null at every other event and for every other tool. It is untrusted text: only read, never run.
    /// </summary>
    public string? ShellCommand { get; init; }

    /// <summary>How <see cref="ShellCommand"/> is written; it means nothing when there is no command.</summary>
    public ShellSyntax ShellSyntax { get; init; }
}
