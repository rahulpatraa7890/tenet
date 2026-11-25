using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Stores what the AI wrote into files (R-PAT-4).</summary>
public interface IAiEditStore
{
    /// <summary>
    /// Stores one AI edit of a stored session: true when stored, false when one with the same session, line offset and
    /// seq is already stored (nothing changes). Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> AddAsync(NewAiEdit aiEdit, CancellationToken cancellationToken);

    /// <summary>Returns the AI edits of a session in the order they were stored; empty when it has none; fails with DatabaseBusy.</summary>
    Task<Result<IReadOnlyList<AiEdit>>> ListBySessionAsync(string sessionId, CancellationToken cancellationToken);
}
