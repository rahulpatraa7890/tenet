using Tenet.Core.Results;

namespace Tenet.Core.Domain;

/// <summary>
/// The one transition function of the cluster lifecycle (R-PAT-8): open → proposed when the independent size reaches
/// <c>learning.cluster_threshold</c> (SPEC.md §7.4), proposed → closed (SPEC.md §7.5). Every other move is an error.
/// </summary>
public static class ClusterLifecycle
{
    /// <summary>The status after moving from <paramref name="from"/> to <paramref name="to"/>, or TransitionNotAllowed.</summary>
    public static Result<ClusterStatus> Transition(ClusterStatus from, ClusterStatus to) =>
        (from, to) is (ClusterStatus.Open, ClusterStatus.Proposed) or (ClusterStatus.Proposed, ClusterStatus.Closed)
            ? Result<ClusterStatus>.Success(to)
            : Result<ClusterStatus>.Failure(new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"A cluster cannot move from {from} to {to} (R-PAT-8).")));
}
