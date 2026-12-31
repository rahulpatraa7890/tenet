using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The breaks the model scorecard counts (SPEC.md §7.21; FR-26; R-PAT-4).</summary>
public interface IModelBreakStore
{
    /// <summary>
    /// The breaks of <see cref="IModelProfileStore.ListAsync"/> over the same window, by the same definition but over the
    /// violations a hook recorded right after an AI edit only, counted per model, rule, file and the UTC day a hook
    /// last saw each break, so that a rule's breaks from before its approval day can be told apart. A false-alarm mark
    /// on a violation of any source still removes the break. Ordered ordinally by model, then rule id, then file, then
    /// day. Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<ModelRuleBreaks>>> ListByDayAsync(DateTimeOffset now, int windowDays, CancellationToken cancellationToken);
}
