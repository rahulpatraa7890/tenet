using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>Stores normalised transcript events (R-PAT-4).</summary>
public interface IEventStore
{
    /// <summary>Stores one event of a stored session and returns its id.</summary>
    Task<long> AddAsync(NewEvent newEvent, CancellationToken cancellationToken);

    /// <summary>Returns the events of a session in the order they were stored; empty when it has none.</summary>
    Task<IReadOnlyList<Event>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken);
}
