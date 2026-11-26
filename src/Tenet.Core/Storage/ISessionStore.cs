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

    /// <summary>
    /// Notes that the session's transcript is missing (SPEC.md §7.1 step 3): true only for the call that notes it first,
    /// so the warning is logged once per session; false when it was already noted or no such session is stored. Fails
    /// with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> NoteTranscriptMissingAsync(string sessionId, CancellationToken cancellationToken);
}
