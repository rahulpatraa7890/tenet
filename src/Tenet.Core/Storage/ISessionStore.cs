using Tenet.Core.Domain;
using Tenet.Core.Redaction;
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

    /// <summary>
    /// Stores the session's current <paramref name="model"/> (SPEC.md §7.9; null keeps the stored one) and its
    /// <paramref name="status"/>: ended at <paramref name="at"/> (the Stop hook, §3.1), or active again with no end time.
    /// The read offset is kept. True when the session is stored, false when it is not (nothing changes). Fails with
    /// KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> UpdateStateAsync(
        string sessionId,
        Redacted<string>? model,
        SessionStatus status,
        DateTimeOffset at,
        CancellationToken cancellationToken);

    /// <summary>Every stored session that has a transcript path, oldest first (<c>tenet sync</c>); fails with DatabaseBusy.</summary>
    Task<Result<IReadOnlyList<Session>>> ListWithTranscriptAsync(CancellationToken cancellationToken);
}
