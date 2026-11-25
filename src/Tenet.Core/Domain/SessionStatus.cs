namespace Tenet.Core.Domain;

/// <summary>Whether an AI session is still going (SPEC.md §3.1: the Stop hook closes it).</summary>
public enum SessionStatus
{
    /// <summary>The session is running or was not closed yet.</summary>
    Active,

    /// <summary>The Stop hook closed the session.</summary>
    Ended,
}
