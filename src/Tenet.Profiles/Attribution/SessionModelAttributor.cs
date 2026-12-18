using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Results;

namespace Tenet.Profiles.Attribution;

/// <summary>
/// Agent hook: the session's current model (SPEC.md §7.9), as <see cref="Models.SessionModelResolver"/> stored it;
/// <c>unknown</c> when the session names none.
/// </summary>
public sealed class SessionModelAttributor : IModelAttributor
{
    /// <inheritdoc />
    public Task<Result<string>> AttributeAsync(ModelAttributionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var model = string.IsNullOrWhiteSpace(input.SessionModel) ? ModelName.Unknown : input.SessionModel;
        return Task.FromResult(Result<string>.Success(model));
    }
}
