using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>Stores what the AI wrote into files (R-PAT-4).</summary>
public interface IAiEditStore
{
    /// <summary>Stores one AI edit of a stored session and returns its id.</summary>
    Task<long> AddAsync(NewAiEdit aiEdit, CancellationToken cancellationToken);

    /// <summary>Returns the AI edits of a session in the order they were stored; empty when it has none.</summary>
    Task<IReadOnlyList<AiEdit>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken);
}
