using Tenet.Core.Hooks;
using Tenet.Core.Profiles;

namespace Tenet.Profiles.Models;

/// <summary>SPEC.md §7.9 step 1: in a <c>model-switch</c> hook call, the model its payload names.</summary>
public sealed class ModelSwitchPayloadModel : IModelResolver
{
    /// <inheritdoc />
    public string? Resolve(ModelResolutionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Event == HookEvent.ModelSwitch ? NamedModel.Of(input.PayloadModel) : null;
    }
}
