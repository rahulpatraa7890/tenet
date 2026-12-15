using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Results;

namespace Tenet.Profiles.Attribution;

/// <summary>
/// CI: always <c>unknown</c>, because its fresh database has no AI edits (SPEC.md §7.9; DECISIONS W4-f T5.1-3).
/// </summary>
public sealed class UnknownModelAttributor : IModelAttributor
{
    private static readonly Task<Result<string>> Unknown = Task.FromResult(Result<string>.Success(ModelName.Unknown));

    /// <inheritdoc />
    public Task<Result<string>> AttributeAsync(ModelAttributionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Unknown;
    }
}
