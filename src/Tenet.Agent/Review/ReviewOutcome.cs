using Tenet.Core.Checks;

namespace Tenet.Agent.Review;

/// <summary>What one review choice did (SPEC.md §7.7; DECISIONS P3-9).</summary>
public enum ReviewOutcomeKind
{
    /// <summary>The rule file and its test file were written and the candidate approved.</summary>
    Approved,

    /// <summary>The edited candidate was validated and saved.</summary>
    Edited,

    /// <summary>The candidate was rejected.</summary>
    Rejected,

    /// <summary>The edit changed nothing.</summary>
    Unchanged,

    /// <summary>The choice was refused; nothing was approved or saved. The message says why.</summary>
    Refused,
}

/// <summary>
/// The outcome of approve, edit or reject (SPEC.md §7.7): its kind, a message in Tenet's own words (it may carry a stored
/// candidate's text, so the CLI escapes it), the conflicts that refused it, and notes about steps after an approval that
/// did not complete (the approval stands).
/// </summary>
public sealed record ReviewOutcome(ReviewOutcomeKind Kind, string Message, IReadOnlyList<RuleConflict> Conflicts, IReadOnlyList<string> Notes)
{
    internal static ReviewOutcome Refused(string message) => new(ReviewOutcomeKind.Refused, message, [], []);

    internal static ReviewOutcome RefusedFor(IReadOnlyList<RuleConflict> conflicts, string message) =>
        new(ReviewOutcomeKind.Refused, message, conflicts, []);

    internal static ReviewOutcome Done(ReviewOutcomeKind kind, string message, IReadOnlyList<string>? notes = null) =>
        new(kind, message, [], notes ?? []);
}
