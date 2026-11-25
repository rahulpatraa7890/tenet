namespace Tenet.Core.Hooks;

/// <summary>One hook call in Tenet's own terms (SPEC.md §3.2); the rest of the code never sees a tool's payload.</summary>
/// <param name="Event">The event that fired.</param>
/// <param name="WorkingDirectory">The folder the tool ran in; the repository is found from it (SPEC.md §7.1).</param>
public abstract record HookRequest(HookEvent Event, string WorkingDirectory);
