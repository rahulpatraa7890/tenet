using Tenet.Core.Profiles;

namespace Tenet.Profiles.Models;

/// <summary>The steps of SPEC.md §7.9 in their order, for the composition root to give to <see cref="SessionModelResolver"/>.</summary>
public static class ModelResolutionSteps
{
    /// <summary>Model switch, session start, ingested transcript, stored model; <c>unknown</c> is the resolver's fallback.</summary>
    public static IReadOnlyList<IModelResolver> InSpecOrder() =>
    [
        new ModelSwitchPayloadModel(),
        new SessionStartPayloadModel(),
        new IngestedTranscriptModel(),
        new StoredSessionModel(),
    ];
}
