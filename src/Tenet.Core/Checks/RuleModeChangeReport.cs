namespace Tenet.Core.Checks;

/// <summary>
/// What a change of a rule's mode did (DECISIONS W4-d T4.9 (3), (4); T4.9-a): its outcome, the problem when the rule file or
/// the rules folder did not load, and one note for each later step that did not complete or that the developer should know
/// about.
/// </summary>
public sealed record RuleModeChangeReport(RuleModeChangeOutcome Outcome, IReadOnlyList<string> Notes, string? Problem = null);

/// <summary>The outcome of setting a rule's mode.</summary>
public enum RuleModeChangeOutcome
{
    /// <summary>The new mode was written into the rule file.</summary>
    Changed,

    /// <summary>The rule already had that mode; nothing was written.</summary>
    AlreadyInMode,

    /// <summary>The lifecycle refused the move (Tenet may not raise a mode, R-SEC-7); nothing was written.</summary>
    NotAllowed,

    /// <summary>No rule file has the id; nothing was written.</summary>
    UnknownId,

    /// <summary>The rule file of the id, or the rules folder as a whole, did not load; nothing was written.</summary>
    NotLoaded,
}
