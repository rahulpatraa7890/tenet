using Tenet.Core.Handoff;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The latest handoff state of each session, in the <c>handoffs</c> table (SPEC.md §7.10; R-PAT-4).</summary>
public interface IHandoffStore
{
    /// <summary>
    /// Saves the state of a stored session, replacing its earlier row (DECISIONS P5-3 g), in one short transaction.
    /// Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result> SaveAsync(HandoffState state, DateTimeOffset updatedAt, CancellationToken cancellationToken);

    /// <summary>
    /// The handoffs updated at or after <paramref name="since"/>, newest first (<c>updated_at</c>, then id), for the
    /// 7-day window of HANDOFF.md (SPEC.md §5.6). Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<Domain.Handoff>>> ListUpdatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);
}
