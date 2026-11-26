using Tenet.Core.Hooks;
using Tenet.Core.Profiles;

namespace Tenet.Profiles.Models;

/// <summary>SPEC.md §7.9 step 2: in a <c>session-start</c> hook call, the payload's model when present.</summary>
public sealed class SessionStartPayloadModel : IModelResolver
{
    /// <inheritdoc />
    public string? Resolve(ModelResolutionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Event == HookEvent.SessionStart ? NamedModel.Of(input.PayloadModel) : null;
    }
}
