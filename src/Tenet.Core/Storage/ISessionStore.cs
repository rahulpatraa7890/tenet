using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Stores AI sessions and how far each transcript has been read (R-PAT-4).</summary>
public interface ISessionStore
{
    /// <summary>
    /// Registers a session: true when stored, false when a session with that id is already stored (nothing changes).
    /// Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> AddAsync(NewSession session, CancellationToken cancellationToken);

    /// <summary>Returns the session with <paramref name="id"/>, or null when none is stored; fails with DatabaseBusy.</summary>
    Task<Result<Session?>> GetAsync(string id, CancellationToken cancellationToken);
}
