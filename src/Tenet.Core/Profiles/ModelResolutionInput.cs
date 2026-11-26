using Tenet.Core.Hooks;

namespace Tenet.Core.Profiles;

/// <summary>
/// What one hook call knows about its session's model (SPEC.md §7.9): the <paramref name="Event"/> of the call, the
/// model its payload names (<paramref name="PayloadModel"/>), the newest main-thread model on the transcript lines
/// ingested in this call (<paramref name="IngestedModel"/>), and the model already stored on the session
/// (<paramref name="StoredModel"/>). Each is null when there is none. Values are plain text from the AI tool; the
/// caller redacts the resolved model before storing it (R-SEC-1).
/// </summary>
public sealed record ModelResolutionInput(HookEvent Event, string? PayloadModel, string? IngestedModel, string? StoredModel);
