using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>
/// Renews the learn lease after each candidate stored (SPEC.md §9 "Rule generation in learn"; DECISIONS P3-7 (f), as
/// P2-32 (f); R-PAT-7 Decorator). Reads and transitions pass through. A lost lease, or a busy database while renewing, is
/// this write's failure, so the run stops; the candidate stays stored.
/// </summary>
public sealed class LeaseRenewingRuleCandidateStore : IRuleCandidateStore
{
    private readonly IRuleCandidateStore inner;
    private readonly LearnLease lease;

    /// <summary>Renews <paramref name="lease"/> after each candidate added to <paramref name="inner"/>.</summary>
    public LeaseRenewingRuleCandidateStore(IRuleCandidateStore inner, LearnLease lease)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(lease);
        this.inner = inner;
        this.lease = lease;
    }

    /// <inheritdoc />
    public async Task<Result<long?>> AddAsync(NewRuleCandidate candidate, CancellationToken cancellationToken)
    {
        var added = await inner.AddAsync(candidate, cancellationToken).ConfigureAwait(false);
        if (!added.IsSuccess)
        {
            return added;
        }

        var renewed = await lease.RenewAsync(cancellationToken).ConfigureAwait(false);
        return renewed.IsSuccess ? added : Result<long?>.Failure(renewed.Error);
    }

    /// <inheritdoc />
    public Task<Result<RuleCandidate?>> GetAsync(long id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<RuleCandidate>>> ListProposedAsync(CancellationToken cancellationToken) =>
        inner.ListProposedAsync(cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> TransitionAsync(long id, RuleCandidateStatus to, CancellationToken cancellationToken) =>
        inner.TransitionAsync(id, to, cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> UpdateBacktestAsync(long id, Redacted<string> backtestJson, CancellationToken cancellationToken) =>
        inner.UpdateBacktestAsync(id, backtestJson, cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> UpdateRuleAsync(long id, CandidateRuleUpdate update, CancellationToken cancellationToken) =>
        inner.UpdateRuleAsync(id, update, cancellationToken);
}
