using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Stores clusters of corrections and which corrections they hold (R-PAT-4).</summary>
public interface IClusterStore
{
    /// <summary>
    /// Starts an open cluster with the stored correction <paramref name="correctionId"/>, which is in no cluster yet,
    /// in one transaction; the cluster takes the correction's language (ARCHITECTURE.md §5). Returns the new cluster's
    /// id, or null when that correction is not stored or is already in a cluster (nothing changes). Fails with
    /// DatabaseBusy.
    /// </summary>
    Task<Result<long?>> AddAsync(NewCluster cluster, long correctionId, CancellationToken cancellationToken);

    /// <summary>
    /// Puts the stored correction <paramref name="correctionId"/>, which is in no cluster yet, into the open or proposed
    /// cluster <paramref name="clusterId"/> of the same language, and recomputes the cluster's independent size (SPEC.md
    /// §7.4) in the same transaction. A correction with no rule statement takes <paramref name="ruleStatement"/>. When
    /// the size reaches <paramref name="proposalThreshold"/> (<c>learning.cluster_threshold</c>), an open cluster becomes
    /// proposed in that transaction, through <see cref="ClusterLifecycle"/> (R-PAT-8); a proposed one stays proposed.
    /// NotJoined when either is not stored, the correction is already in a cluster, the cluster is closed or its
    /// language differs (nothing changes). Fails with DatabaseBusy.
    /// </summary>
    Task<Result<ClusterJoin>> AddCorrectionAsync(
        long clusterId, long correctionId, Redacted<string> ruleStatement, int proposalThreshold, CancellationToken cancellationToken);

    /// <summary>Returns the cluster with <paramref name="id"/>, or null when none is stored; fails with DatabaseBusy.</summary>
    Task<Result<Cluster?>> GetAsync(long id, CancellationToken cancellationToken);

    /// <summary>
    /// The open and proposed clusters of <paramref name="language"/>, newest first by creation time, at most
    /// <see cref="ClusteringLimit"/> (the clusters C2 is shown, SPEC.md §7.4); fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<Cluster>>> ListForClusteringAsync(
        Redacted<string> language, CancellationToken cancellationToken);

    /// <summary>
    /// The proposed clusters that have no rule candidate, oldest first by id: the clusters <c>tenet learn</c> generates a
    /// rule for (SPEC.md §9 "Rule generation in learn"; DECISIONS P3-7 (a)). Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<Cluster>>> ListAwaitingGenerationAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Closes cluster <paramref name="clusterId"/> with the close reason <c>not_expressible</c> (SPEC.md §7.5 step 4;
    /// DECISIONS P3-5 b), in one transaction, through <see cref="ClusterLifecycle"/> (R-PAT-8). False, changing nothing,
    /// when the cluster is not stored or has a rule candidate (such a cluster closes only through
    /// <c>IRuleCandidateStore.TransitionAsync</c>, DECISIONS P3-4). Fails with TransitionNotAllowed when the cluster is not
    /// proposed (nothing changes), and with DatabaseBusy.
    /// </summary>
    Task<Result<bool>> CloseNotExpressibleAsync(long clusterId, CancellationToken cancellationToken);

    /// <summary>The close reason of a cluster for which no rule could be written (SPEC.md §7.5 step 4).</summary>
    const string NotExpressible = "not_expressible";

    /// <summary>The most clusters C2 is shown (SPEC.md §7.4).</summary>
    const int ClusteringLimit = 50;
}
