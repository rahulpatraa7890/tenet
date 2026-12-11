namespace Tenet.Core.Storage;

/// <summary>What adding a correction to a cluster did (SPEC.md §7.4).</summary>
public enum ClusterJoin
{
    /// <summary>Nothing changed: the correction or cluster is not stored, the correction is already in a cluster, or the cluster is closed or of another language.</summary>
    NotJoined,

    /// <summary>The correction joined; the cluster's status did not change.</summary>
    Joined,

    /// <summary>The correction joined and the cluster's independent size reached the threshold, so the open cluster became proposed.</summary>
    JoinedAndProposed,
}
