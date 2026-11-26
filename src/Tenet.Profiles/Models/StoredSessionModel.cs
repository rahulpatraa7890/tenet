using Tenet.Core.Profiles;

namespace Tenet.Profiles.Models;

/// <summary>SPEC.md §7.9 step 4: in any hook call, the model already stored on the session.</summary>
public sealed class StoredSessionModel : IModelResolver
{
    /// <inheritdoc />
    public string? Resolve(ModelResolutionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return NamedModel.Of(input.StoredModel);
    }
}
