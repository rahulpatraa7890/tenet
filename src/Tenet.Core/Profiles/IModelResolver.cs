namespace Tenet.Core.Profiles;

/// <summary>
/// One step of finding the session's current model (SPEC.md §6, §7.9; R-PAT-1). Each step reads one source; the steps
/// are tried in the order of §7.9 and the first model named wins.
/// </summary>
public interface IModelResolver
{
    /// <summary>The model this step's source names in <paramref name="input"/>, or null when it names none.</summary>
    string? Resolve(ModelResolutionInput input);
}
