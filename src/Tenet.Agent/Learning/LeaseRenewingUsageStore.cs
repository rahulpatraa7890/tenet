using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>
/// Renews the learn lease after each usage row, that is after each LLM call and each cache answer (SPEC.md §9;
/// DECISIONS P2-32 (f); R-PAT-7 Decorator, approved for this use). A lost lease, or a busy database while renewing,
/// is this write's failure, so the call fails and the run stops; the row itself is kept.
/// </summary>
public sealed class LeaseRenewingUsageStore : ILlmUsageStore
{
    private readonly ILlmUsageStore inner;
    private readonly LearnLease lease;

    /// <summary>Renews <paramref name="lease"/> after each row added to <paramref name="inner"/>.</summary>
    public LeaseRenewingUsageStore(ILlmUsageStore inner, LearnLease lease)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(lease);
        this.inner = inner;
        this.lease = lease;
    }

    /// <inheritdoc />
    public async Task<Result<bool>> AddAsync(NewLlmUsage usage, CancellationToken cancellationToken)
    {
        var added = await inner.AddAsync(usage, cancellationToken).ConfigureAwait(false);
        if (!added.IsSuccess)
        {
            return added;
        }

        var renewed = await lease.RenewAsync(cancellationToken).ConfigureAwait(false);
        return renewed.IsSuccess ? added : Result<bool>.Failure(renewed.Error);
    }
}
