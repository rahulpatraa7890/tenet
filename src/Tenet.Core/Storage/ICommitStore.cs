using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>Stores git commits (R-PAT-4).</summary>
public interface ICommitStore
{
    /// <summary>Records a commit; returns false, changing nothing, when a commit with that sha is already stored.</summary>
    Task<bool> AddAsync(NewCommit commit, CancellationToken cancellationToken);

    /// <summary>Returns the commit with <paramref name="sha"/>, or null when none is stored.</summary>
    Task<Commit?> GetAsync(string sha, CancellationToken cancellationToken);
}
