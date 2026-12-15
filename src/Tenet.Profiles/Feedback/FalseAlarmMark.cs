namespace Tenet.Profiles.Feedback;

/// <summary>
/// What <c>tenet wrong</c> did with a violation; <c>Refusal</c> says why when it was refused (DECISIONS W4-d T4.9 (1)), and
/// <c>RuleId</c> is the marked violation's rule, whose health is evaluated next (DECISIONS T4.10-r3).
/// </summary>
public sealed record FalseAlarmMark(FalseAlarmMarkOutcome Outcome, string? Refusal = null, string? RuleId = null);

/// <summary>The outcome of marking one violation a false alarm.</summary>
public enum FalseAlarmMarkOutcome
{
    /// <summary>The violation is now <c>wrong</c> or <c>not_wanted</c>.</summary>
    Marked,

    /// <summary>No violation has the id.</summary>
    UnknownId,

    /// <summary>The violation cannot be marked: it is not open or fixed, or its rule was in shadow mode.</summary>
    Refused,
}
