using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Stores normalised transcript events (R-PAT-4).</summary>
public interface IEventStore
{
    /// <summary>
    /// Stores one event of a stored session: true when stored, false when one with the same session, line offset and
    /// seq is already stored (nothing changes). Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> AddAsync(NewEvent newEvent, CancellationToken cancellationToken);

    /// <summary>Returns the events of a session in the order they were stored; empty when it has none; fails with DatabaseBusy.</summary>
    Task<Result<IReadOnlyList<Event>>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken);
}
