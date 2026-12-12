using Tenet.Core.Results;

namespace Tenet.Core.Domain;

/// <summary>
/// The one transition function of the rule candidate lifecycle (R-PAT-8; DECISIONS P3-4 d): proposed → approved and
/// proposed → rejected (SPEC.md §7.7). Every other move is an error.
/// </summary>
public static class RuleCandidateLifecycle
{
    /// <summary>The status after moving from <paramref name="from"/> to <paramref name="to"/>, or TransitionNotAllowed.</summary>
    public static Result<RuleCandidateStatus> Transition(RuleCandidateStatus from, RuleCandidateStatus to) =>
        (from, to) is (RuleCandidateStatus.Proposed, RuleCandidateStatus.Approved)
            or (RuleCandidateStatus.Proposed, RuleCandidateStatus.Rejected)
            ? Result<RuleCandidateStatus>.Success(to)
            : Result<RuleCandidateStatus>.Failure(new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"A rule candidate cannot move from {from} to {to} (R-PAT-8).")));
}
