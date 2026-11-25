namespace Tenet.Core.Domain;

/// <summary>The lifecycle of a rule candidate: proposed, then approved or rejected (R-PAT-8).</summary>
public enum RuleCandidateStatus
{
    /// <summary>Waiting for the developer.</summary>
    Proposed,

    /// <summary>The developer approved it; a rule file exists.</summary>
    Approved,

    /// <summary>The developer rejected it.</summary>
    Rejected,
}
