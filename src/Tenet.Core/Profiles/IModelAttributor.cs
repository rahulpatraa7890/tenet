using Tenet.Core.Results;

namespace Tenet.Core.Profiles;

/// <summary>
/// Decides which model a violation belongs to (SPEC.md §6, §7.9; R-PAT-1). The enforcement point picks the strategy:
/// the session's model in an agent hook, the recorded AI edit's model at pre-commit and in <c>tenet check</c>, and
/// <c>unknown</c> in CI (DECISIONS W4-f T5.1-3).
/// </summary>
public interface IModelAttributor
{
    /// <summary>
    /// The model of the hit that <paramref name="input"/> describes, or <c>unknown</c> (never empty). Fails with
    /// DatabaseBusy when a strategy that reads the database cannot.
    /// </summary>
    Task<Result<string>> AttributeAsync(ModelAttributionInput input, CancellationToken cancellationToken);
}
