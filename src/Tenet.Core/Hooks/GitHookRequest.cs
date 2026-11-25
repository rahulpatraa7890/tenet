namespace Tenet.Core.Hooks;

/// <summary>A hook call from git; git sends no payload, so the event and the folder are all there is.</summary>
/// <param name="Event">The event that fired.</param>
/// <param name="WorkingDirectory">The folder git ran the hook in: the top of the working tree.</param>
public sealed record GitHookRequest(HookEvent Event, string WorkingDirectory) : HookRequest(Event, WorkingDirectory);
