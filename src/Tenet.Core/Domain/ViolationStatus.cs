namespace Tenet.Core.Domain;

/// <summary>The lifecycle of a violation (ARCHITECTURE.md §5): open, then one of the closing states.</summary>
public enum ViolationStatus
{
    /// <summary>Reported and not yet resolved.</summary>
    Open,

    /// <summary>A later check of the same file in the same session no longer reports it.</summary>
    Fixed,

    /// <summary>Marked a false alarm: the pattern matched wrongly (<c>tenet wrong --reason mismatch</c>).</summary>
    Wrong,

    /// <summary>Marked a false alarm: the rule is not wanted here (<c>tenet wrong --reason not-wanted</c>).</summary>
    NotWanted,

    /// <summary>Suppressed by a <c>tenet-ignore</c> comment with a reason.</summary>
    Suppressed,

    /// <summary>A developer bypassed it with a stated reason.</summary>
    Bypassed,
}
