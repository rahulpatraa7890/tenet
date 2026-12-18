using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Agent.Review;

/// <summary>
/// <c>tenet review</c> (SPEC.md §2, §7.7; DECISIONS P3-9 (m)): lists the proposed candidates, shows one with its evidence,
/// examples and conflicts, and approves (<see cref="RuleApproval"/>), edits (<see cref="CandidateEditing"/>) or rejects
/// it. It holds no LLM code; the prompt is the CLI's. Reject is <c>TransitionAsync(Rejected)</c> only (P3-9 (i)).
/// </summary>
public sealed class ReviewService
{
    private readonly IRuleCandidateStore candidates;
    private readonly ReviewMaterials materials;
    private readonly IRuleConflictChecker conflicts;
    private readonly RuleApproval approval;
    private readonly CandidateEditing editing;
    private readonly IRedactor redactor;

    public ReviewService(
        IRuleCandidateStore candidates,
        ReviewMaterials materials,
        IRuleConflictChecker conflicts,
        RuleApproval approval,
        CandidateEditing editing,
        IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(conflicts);
        ArgumentNullException.ThrowIfNull(approval);
        ArgumentNullException.ThrowIfNull(editing);
        ArgumentNullException.ThrowIfNull(redactor);
        this.candidates = candidates;
        this.materials = materials;
        this.conflicts = conflicts;
        this.approval = approval;
        this.editing = editing;
        this.redactor = redactor;
    }

    /// <summary>The proposed candidates, by id.</summary>
    public Task<Result<IReadOnlyList<RuleCandidate>>> ListAsync(CancellationToken cancellationToken) => candidates.ListProposedAsync(cancellationToken);

    /// <summary>
    /// Candidate <paramref name="candidateId"/> as review shows it, or null when it is no longer proposed. A check engine
    /// failure in the conflict check is the result's failure; any other problem of the check is shown.
    /// </summary>
    public async Task<Result<CandidateReview?>> ShowAsync(long candidateId, CancellationToken cancellationToken)
    {
        var found = await RuleApproval.ProposedAsync(candidates, candidateId, "review", cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess || found.Value.Candidate is not { } candidate)
        {
            return found.IsSuccess ? Result<CandidateReview?>.Success(null) : Result<CandidateReview?>.Failure(found.Error);
        }

        var material = await materials.ForAsync(candidate, cancellationToken).ConfigureAwait(false);
        if (!material.IsSuccess)
        {
            return Result<CandidateReview?>.Failure(material.Error);
        }

        var examples = material.Value.Examples;
        var listed = await conflicts.FindAsync(candidate.Language, [.. examples.Valid.Select(redactor.Redact)], cancellationToken).ConfigureAwait(false);
        if (!listed.IsSuccess && !EngineFailures.IsRulesProblem(listed.Error))
        {
            return Result<CandidateReview?>.Failure(EngineFailures.AsEngineFailure(listed.Error));
        }

        var evidence = BacktestEvidenceJson.Parse(candidate.BacktestJson);
        return Result<CandidateReview?>.Success(new CandidateReview(
            candidate,
            material.Value.Corrections,
            examples,
            evidence.IsSuccess ? evidence.Value : null,
            listed.IsSuccess ? listed.Value : [],
            listed.IsSuccess ? null : listed.Error.Message));
    }

    /// <summary>Approves candidate <paramref name="candidateId"/> (<see cref="RuleApproval"/>).</summary>
    public Task<Result<ReviewOutcome>> ApproveAsync(long candidateId, CancellationToken cancellationToken) =>
        approval.ApproveAsync(candidateId, cancellationToken);

    /// <summary>Edits candidate <paramref name="candidateId"/> (<see cref="CandidateEditing"/>).</summary>
    public Task<Result<ReviewOutcome>> EditAsync(long candidateId, CancellationToken cancellationToken) =>
        editing.EditAsync(candidateId, cancellationToken);

    /// <summary>Rejects candidate <paramref name="candidateId"/>: a learned candidate's cluster closes with it.</summary>
    public async Task<Result<ReviewOutcome>> RejectAsync(long candidateId, CancellationToken cancellationToken)
    {
        var moved = await candidates.TransitionAsync(candidateId, RuleCandidateStatus.Rejected, cancellationToken).ConfigureAwait(false);
        if (!moved.IsSuccess && moved.Error.Code != ErrorCode.TransitionNotAllowed)
        {
            return Result<ReviewOutcome>.Failure(moved.Error);
        }

        return Result<ReviewOutcome>.Success(moved.IsSuccess && moved.Value
            ? ReviewOutcome.Done(ReviewOutcomeKind.Rejected, "rejected.")
            : ReviewOutcome.Refused("reject refused: the candidate is no longer waiting for review."));
    }
}
