using Tenet.Core.Results;

namespace Tenet.Core.Domain;

/// <summary>
/// The one transition function of the violation lifecycle (R-PAT-8; DECISIONS W4-d): a new violation starts open, or
/// suppressed by a <c>tenet-ignore</c> comment; open → fixed / wrong / not_wanted / suppressed / bypassed, and
/// fixed → wrong / not_wanted, and fixed → open when the fixed hit comes back (owner decision 2026-12-14), and
/// suppressed → open and bypassed → open when the hit is reported again (DECISIONS W4-f T4.3-3). Every other move,
/// including marking a wrong violation again, is an error.
/// </summary>
public static class ViolationLifecycle
{
    /// <summary>The status a new violation is stored with, or TransitionNotAllowed when it cannot start there.</summary>
    public static Result<ViolationStatus> Start(ViolationStatus status) =>
        status is ViolationStatus.Open or ViolationStatus.Suppressed
            ? Result<ViolationStatus>.Success(status)
            : Result<ViolationStatus>.Failure(new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"A new violation cannot start as {status} (R-PAT-8).")));

    /// <summary>The status after moving from <paramref name="from"/> to <paramref name="to"/>, or TransitionNotAllowed.</summary>
    public static Result<ViolationStatus> Transition(ViolationStatus from, ViolationStatus to) =>
        (from, to) is (ViolationStatus.Open, not ViolationStatus.Open)
            or (ViolationStatus.Fixed, ViolationStatus.Wrong or ViolationStatus.NotWanted or ViolationStatus.Open)
            or (ViolationStatus.Suppressed or ViolationStatus.Bypassed, ViolationStatus.Open)
            ? Result<ViolationStatus>.Success(to)
            : Result<ViolationStatus>.Failure(new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"A violation cannot move from {from} to {to} (R-PAT-8).")));
}
