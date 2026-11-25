using Tenet.Core.Domain;

namespace Tenet.Core.Hooks;

/// <summary>A hook call from an AI tool, naming its session (SPEC.md §3.2, §7.1 step 1).</summary>
/// <param name="Event">The event that fired.</param>
/// <param name="WorkingDirectory">The session's working directory (<c>cwd</c>).</param>
/// <param name="Tool">The AI tool that called the hook.</param>
/// <param name="SessionId">The tool's id for the session.</param>
/// <param name="TranscriptPath">The session's transcript file as the tool gave it, or null when the payload has none.</param>
/// <param name="Model">The model the payload names (session start, model switch), or null when it names none (SPEC.md §7.9).</param>
public sealed record AgentHookRequest(
    HookEvent Event,
    string WorkingDirectory,
    AiTool Tool,
    string SessionId,
    string? TranscriptPath,
    string? Model)
    : HookRequest(Event, WorkingDirectory);
