using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>Stores AI sessions and how far each transcript has been read (R-PAT-4).</summary>
public interface ISessionStore
{
    /// <summary>Registers a session; returns false, changing nothing, when a session with that id is already stored.</summary>
    Task<bool> AddAsync(NewSession session, CancellationToken cancellationToken);

    /// <summary>Returns the session with <paramref name="id"/>, or null when none is stored.</summary>
    Task<Session?> GetAsync(string id, CancellationToken cancellationToken);
}
