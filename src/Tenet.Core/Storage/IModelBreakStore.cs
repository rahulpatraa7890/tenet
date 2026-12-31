using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The breaks the model scorecard counts (SPEC.md §7.21; FR-26; R-PAT-4).</summary>
public interface IModelBreakStore
{
    /// <summary>
    /// The breaks of <see cref="IModelProfileStore.ListAsync"/> over the same window, by the same definition, counted per
    /// model, rule and the UTC day each break was last seen, so that a rule's breaks from before its approval day can be
    /// told apart. Ordered ordinally by model, then rule id, then day. Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<ModelRuleBreaks>>> ListByDayAsync(DateTimeOffset now, int windowDays, CancellationToken cancellationToken);
}
