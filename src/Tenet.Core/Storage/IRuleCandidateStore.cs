using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Stores rule candidates and moves them through their lifecycle (R-PAT-4, R-PAT-8; SPEC.md §7.5–§7.7; DECISIONS P3-4).</summary>
public interface IRuleCandidateStore
{
    /// <summary>
    /// Stores <paramref name="candidate"/> as proposed, in one transaction, and returns its id. Returns null, storing
    /// nothing, for a learned candidate whose cluster is not stored, is not proposed, or already has a candidate (at most
    /// one per cluster, ever). Fails with KeyFormatInvalid when the rule id, pack name or source rule is not a slug or the
    /// language is not a canonical ast-grep name (the value is never echoed), with RuleIdInUse when another proposed
    /// candidate holds the rule id, and with DatabaseBusy.
    /// </summary>
    Task<Result<long?>> AddAsync(NewRuleCandidate candidate, CancellationToken cancellationToken);

    /// <summary>Returns the candidate with <paramref name="id"/>, or null when none is stored; fails with DatabaseBusy.</summary>
    Task<Result<RuleCandidate?>> GetAsync(long id, CancellationToken cancellationToken);

    /// <summary>The proposed candidates, by id (the order review shows them, SPEC.md §7.7); fails with DatabaseBusy.</summary>
    Task<Result<IReadOnlyList<RuleCandidate>>> ListProposedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Moves candidate <paramref name="id"/> to <paramref name="to"/> through <see cref="RuleCandidateLifecycle"/>, in one
    /// transaction. A learned candidate's cluster is closed in that transaction through <see cref="ClusterLifecycle"/>,
    /// with the close reason <c>approved</c> or <c>rejected</c>. False when no such candidate is stored. Fails with
    /// TransitionNotAllowed when either lifecycle refuses the move (nothing changes), and with DatabaseBusy.
    /// </summary>
    Task<Result<bool>> TransitionAsync(long id, RuleCandidateStatus to, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the edited fields of candidate <paramref name="id"/> (summary, rationale, globs, rule object, message) and its
    /// backtest evidence after a developer's edit in <c>tenet review</c> (SPEC.md §7.7; DECISIONS P3-9 (b), (v)), in one
    /// transaction; with a <c>DroppedFixReason</c> the stored fix is cleared and that reason stored (DECISIONS W4-e). False
    /// when no such candidate is stored. Fails with TransitionNotAllowed when the candidate is no longer proposed (nothing
    /// changes), and with DatabaseBusy.
    /// </summary>
    Task<Result<bool>> UpdateRuleAsync(long id, CandidateRuleUpdate update, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the backtest evidence of the proposed candidate <paramref name="id"/> with <paramref name="backtestJson"/>,
    /// in one transaction that reads the status inside it (SPEC.md §7.6; DECISIONS P3-6b c). False when no such candidate
    /// is stored. Fails with TransitionNotAllowed when the candidate is not proposed (nothing changes), and with DatabaseBusy.
    /// </summary>
    Task<Result<bool>> UpdateBacktestAsync(long id, Redacted<string> backtestJson, CancellationToken cancellationToken);
}
