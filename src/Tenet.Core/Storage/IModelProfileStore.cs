using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Model profiles, computed from <c>violations</c> on read by a query, not a SQL view or a stored table (R-PAT-4;
/// SPEC.md §6, §7.9; ARCHITECTURE.md §5; DECISIONS W4-f T5.2-1). Also fails with DatabaseBusy.
/// </summary>
public interface IModelProfileStore
{
    /// <summary>
    /// Every (model, rule) with at least one break in the <paramref name="windowDays"/> days up to <paramref name="now"/>,
    /// ordered ordinally by model, then by rule id. A break is a distinct (model, rule, file, content hash) group of warn
    /// and block violations whose model is known (not <c>unknown</c>); a group with any row marked wrong, not_wanted,
    /// suppressed or bypassed is a false alarm, not a break, as in rule health (SPEC.md §7.9, §7.12; DECISIONS W4-f
    /// T4.10-2, T5.2-2). Shadow-mode violations are never counted.
    /// </summary>
    Task<Result<IReadOnlyList<ModelRuleProfile>>> ListAsync(DateTimeOffset now, int windowDays, CancellationToken cancellationToken);
}
