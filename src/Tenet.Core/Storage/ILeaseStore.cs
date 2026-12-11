using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The leases of the <c>leases</c> table (SPEC.md §9 "One learn at a time"; DECISIONS P2-22; R-PAT-4). Each write is one
/// short <c>BEGIN IMMEDIATE</c> transaction. Every member fails with KeyFormatInvalid or DatabaseBusy.
/// </summary>
public interface ILeaseStore
{
    /// <summary>
    /// Takes lease <paramref name="name"/> for <paramref name="holder"/> until <paramref name="expiresAt"/>: true when it
    /// was free or stale at <paramref name="now"/> (a stale lease is taken over), false when another live lease holds it.
    /// </summary>
    Task<Result<bool>> TakeAsync(string name, string holder, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Moves the expiry of the lease to <paramref name="expiresAt"/>; false when <paramref name="holder"/> no longer holds it.</summary>
    Task<Result<bool>> RenewAsync(string name, string holder, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Deletes the lease; false when <paramref name="holder"/> no longer holds it, which is then left alone.</summary>
    Task<Result<bool>> ReleaseAsync(string name, string holder, CancellationToken cancellationToken);
}
