namespace Tenet.Core.Domain;

/// <summary>The lifecycle of a cluster: open, then proposed, then closed (R-PAT-8).</summary>
public enum ClusterStatus
{
    /// <summary>Collecting corrections.</summary>
    Open,

    /// <summary>Reached the independence threshold; a rule is being generated or reviewed.</summary>
    Proposed,

    /// <summary>Finished: a rule was decided, or no rule could be written.</summary>
    Closed,
}
