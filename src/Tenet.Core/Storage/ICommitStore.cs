using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Stores git commits (R-PAT-4).</summary>
public interface ICommitStore
{
    /// <summary>
    /// Records a commit: true when stored, false when a commit with that sha, or with that patch id when it has one, is
    /// already stored (nothing changes; SPEC.md §7.1). Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> AddAsync(NewCommit commit, CancellationToken cancellationToken);

    /// <summary>Returns the commit with <paramref name="sha"/>, or null when none is stored; fails with DatabaseBusy.</summary>
    Task<Result<Commit?>> GetAsync(string sha, CancellationToken cancellationToken);

    /// <summary>The number of stored commits (plain sync records HEAD only when it is 0, SPEC.md §7.1); fails with DatabaseBusy.</summary>
    Task<Result<long>> GetCountAsync(CancellationToken cancellationToken);
}
