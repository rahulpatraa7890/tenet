using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Learning;

/// <summary>
/// The <c>learn</c> lease of one run (SPEC.md §9 "One learn at a time"; DECISIONS P2-22, P2-32 (f)): held under a new
/// GUID, it expires 15 minutes after it was taken or last renewed; a stale lease is taken over.
/// </summary>
public sealed class LearnLease
{
    /// <summary>The lease row's name.</summary>
    public const string Name = "learn";

    /// <summary>How long a lease lives after it was taken or last renewed.</summary>
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(15);

    private readonly ILeaseStore store;
    private readonly IClock clock;

    private LearnLease(ILeaseStore store, IClock clock, string holder)
    {
        this.store = store;
        this.clock = clock;
        Holder = holder;
    }

    /// <summary>This run's holder id: a GUID as 32 lowercase hex digits.</summary>
    public string Holder { get; }

    /// <summary>A lease for a new run, under a new holder id.</summary>
    public static LearnLease Create(ILeaseStore store, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        return new LearnLease(store, clock, Guid.NewGuid().ToString("N"));
    }

    /// <summary>True when this run now holds the lease; false when another run holds a live one. Fails with DatabaseBusy.</summary>
    public Task<Result<bool>> TakeAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return store.TakeAsync(Name, Holder, now, now + Duration, cancellationToken);
    }

    /// <summary>Renews the lease for another <see cref="Duration"/>; LeaseLost when another run took it over, or DatabaseBusy.</summary>
    public async Task<Result> RenewAsync(CancellationToken cancellationToken)
    {
        var renewed = await store.RenewAsync(Name, Holder, clock.UtcNow + Duration, cancellationToken).ConfigureAwait(false);
        if (!renewed.IsSuccess)
        {
            return Result.Failure(renewed.Error);
        }

        return renewed.Value
            ? Result.Success()
            : Result.Failure(new Error(
                ErrorCode.LeaseLost,
                "Another tenet learn took over this run's lease, which had not been renewed for 15 minutes; this run stopped."));
    }

    /// <summary>Deletes the lease; false when this run no longer held it. Fails with DatabaseBusy.</summary>
    public Task<Result<bool>> ReleaseAsync(CancellationToken cancellationToken) => store.ReleaseAsync(Name, Holder, cancellationToken);
}
