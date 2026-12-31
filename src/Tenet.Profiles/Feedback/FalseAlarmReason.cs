namespace Tenet.Profiles.Feedback;

/// <summary>Why a developer marks a violation a false alarm (<c>tenet wrong --reason</c>; SPEC.md §2, §7.12).</summary>
public enum FalseAlarmReason
{
    /// <summary><c>mismatch</c>: the pattern matched wrongly; the violation becomes <c>wrong</c>.</summary>
    Mismatch,

    /// <summary><c>not-wanted</c>: the rule is right but not wanted here; the violation becomes <c>not_wanted</c>.</summary>
    NotWanted,
}
