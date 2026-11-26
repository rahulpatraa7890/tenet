using Tenet.Core.Profiles;

namespace Tenet.Profiles.Models;

/// <summary>
/// SPEC.md §7.9 step 3: in any hook call, the newest model named on a main-thread AI line ingested in this call. It
/// comes before the stored model, so a resume or a <c>/model</c> switch shows up at the next assistant line.
/// </summary>
public sealed class IngestedTranscriptModel : IModelResolver
{
    /// <inheritdoc />
    public string? Resolve(ModelResolutionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return NamedModel.Of(input.IngestedModel);
    }
}
