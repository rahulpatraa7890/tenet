using Tenet.Core.Domain;
using Tenet.Core.Profiles;

namespace Tenet.Profiles.Models;

/// <summary>
/// Finds the session's current model for one hook call (SPEC.md §7.9): the first step that names a model wins, and
/// <see cref="ModelName.Unknown"/> when none does (step 5). The result is plain text; the caller redacts it before
/// storing it on the session (R-SEC-1).
/// </summary>
public sealed class SessionModelResolver
{
    private readonly IModelResolver[] steps;

    /// <summary>Tries <paramref name="steps"/> in the order given (<see cref="ModelResolutionSteps.InSpecOrder"/>).</summary>
    public SessionModelResolver(IEnumerable<IModelResolver> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        this.steps = [.. steps];
    }

    /// <summary>The session's current model for the call described by <paramref name="input"/>.</summary>
    public string Resolve(ModelResolutionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        foreach (var step in steps)
        {
            if (step.Resolve(input) is { } model)
            {
                return model;
            }
        }

        return ModelName.Unknown;
    }
}
