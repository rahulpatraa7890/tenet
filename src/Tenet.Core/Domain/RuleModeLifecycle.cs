using Tenet.Core.Results;

namespace Tenet.Core.Domain;

/// <summary>
/// The one transition function of a rule's mode (R-PAT-8; SPEC.md §4.1): a developer may set any other mode, Tenet on its
/// own may only lower it, never raise it (R-SEC-7, hard rule 12). Setting the mode a rule already has is not a move.
/// </summary>
public static class RuleModeLifecycle
{
    /// <summary>The mode after <paramref name="actor"/> moves a rule from <paramref name="from"/> to <paramref name="to"/>, or TransitionNotAllowed.</summary>
    public static Result<RuleMode> Transition(RuleMode from, RuleMode to, RuleModeActor actor) =>
        from != to && (actor == RuleModeActor.Developer || to < from)
            ? Result<RuleMode>.Success(to)
            : Result<RuleMode>.Failure(new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"{actor} cannot move a rule's mode from {from} to {to} (R-PAT-8, R-SEC-7).")));
}
