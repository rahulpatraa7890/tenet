using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>
/// Renews the learn lease after each commit the silent detector stores as processed, its stored batch (SPEC.md §9;
/// DECISIONS P2-32 (f); R-PAT-7 Decorator, approved for this use). Reads pass through. A lost lease, or a busy database
/// while renewing, is this write's failure, so the detector stops; the commit stays processed.
/// </summary>
public sealed class LeaseRenewingCommitScanStore : ICommitScanStore
{
    private readonly ICommitScanStore inner;
    private readonly LearnLease lease;

    /// <summary>Renews <paramref name="lease"/> after each commit marked in <paramref name="inner"/>.</summary>
    public LeaseRenewingCommitScanStore(ICommitScanStore inner, LearnLease lease)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(lease);
        this.inner = inner;
        this.lease = lease;
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Commit>>> ListUnscannedAsync(CancellationToken cancellationToken) =>
        inner.ListUnscannedAsync(cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> IsPatchScannedAsync(string patchId, string exceptSha, CancellationToken cancellationToken) =>
        inner.IsPatchScannedAsync(patchId, exceptSha, cancellationToken);

    /// <inheritdoc />
    public async Task<Result<bool>> MarkScannedAsync(
        string sha, DateTimeOffset scannedAt, IReadOnlyList<long> matchedAiEditIds, CancellationToken cancellationToken)
    {
        var marked = await inner.MarkScannedAsync(sha, scannedAt, matchedAiEditIds, cancellationToken).ConfigureAwait(false);
        if (!marked.IsSuccess)
        {
            return marked;
        }

        var renewed = await lease.RenewAsync(cancellationToken).ConfigureAwait(false);
        return renewed.IsSuccess ? marked : Result<bool>.Failure(renewed.Error);
    }
}
