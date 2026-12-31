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
    /// and block violations whose model is known (not <c>unknown</c>). A wrong, not_wanted, suppressed or bypassed mark on
    /// any warn or block row of the (rule, file, content hash) group in the window, whatever that row's model
    /// (<c>unknown</c> included), is a false alarm and removes the break for every model, as in rule health (SPEC.md §7.9,
    /// §7.12; DECISIONS W4-f T4.10-2, T5.2-2, T5.2-13). Shadow-mode violations are never counted, and their marks have no
    /// effect.
    /// </summary>
    Task<Result<IReadOnlyList<ModelRuleProfile>>> ListAsync(DateTimeOffset now, int windowDays, CancellationToken cancellationToken);
}
