using System.Globalization;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Profiles.Feedback;

/// <summary>
/// <c>tenet wrong</c>'s work (SPEC.md §2, §7.12; FR-12; DECISIONS W4-d T4.9 (1), W4-f T4.9-1): marks only the given
/// violation a false alarm, <c>wrong</c> for a mismatch and <c>not_wanted</c> for not-wanted, through the violation
/// lifecycle (R-PAT-8). No reason text is stored: the status is the reason. Only an open or fixed violation of a rule in
/// warn or block mode can be marked, since a shadow-mode violation was shown to nobody.
/// </summary>
public sealed class FalseAlarmMarking
{
    // The statuses a violation cannot be marked from, as a developer reads them.
    private static readonly Dictionary<ViolationStatus, string> ClosedStates = new()
    {
        [ViolationStatus.Wrong] = "is already marked mismatch",
        [ViolationStatus.NotWanted] = "is already marked not-wanted",
        [ViolationStatus.Suppressed] = "is suppressed by a tenet-ignore comment",
        [ViolationStatus.Bypassed] = "was bypassed",
    };

    private readonly IViolationStore violations;

    public FalseAlarmMarking(IViolationStore violations)
    {
        ArgumentNullException.ThrowIfNull(violations);
        this.violations = violations;
    }

    /// <summary>Marks the violation <paramref name="id"/>; fails only with the store's error (for example DatabaseBusy).</summary>
    public async Task<Result<FalseAlarmMark>> MarkAsync(long id, FalseAlarmReason reason, CancellationToken cancellationToken)
    {
        var found = await violations.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Result<FalseAlarmMark>.Failure(found.Error);
        }

        if (found.Value is not { } violation)
        {
            return Result<FalseAlarmMark>.Success(new FalseAlarmMark(FalseAlarmMarkOutcome.UnknownId));
        }

        if (Refusal(violation) is { } refusal)
        {
            return Result<FalseAlarmMark>.Success(new FalseAlarmMark(FalseAlarmMarkOutcome.Refused, refusal));
        }

        var to = reason == FalseAlarmReason.Mismatch ? ViolationStatus.Wrong : ViolationStatus.NotWanted;
        var moved = await violations.TransitionAsync([id], to, null, cancellationToken).ConfigureAwait(false);
        if (moved.IsSuccess)
        {
            return Result<FalseAlarmMark>.Success(moved.Value ? new FalseAlarmMark(FalseAlarmMarkOutcome.Marked, RuleId: violation.RuleId) : new FalseAlarmMark(FalseAlarmMarkOutcome.UnknownId));
        }

        // Another run changed the violation between the read and the move; the lifecycle refused the move.
        return moved.Error.Code == ErrorCode.TransitionNotAllowed
            ? Result<FalseAlarmMark>.Success(new FalseAlarmMark(
                FalseAlarmMarkOutcome.Refused, Text(id, "changed while it was being marked; run tenet wrong again to see why")))
            : Result<FalseAlarmMark>.Failure(moved.Error);
    }

    private static string? Refusal(Violation violation)
    {
        if (violation.Mode == RuleMode.Shadow)
        {
            return Text(violation.Id, "belongs to a rule in shadow mode, which is shown to nobody; only a reported violation can be marked");
        }

        return ClosedStates.TryGetValue(violation.Status, out var state)
            ? Text(violation.Id, state + "; only an open or fixed violation can be marked")
            : null;
    }

    private static string Text(long id, string rest) => string.Create(CultureInfo.InvariantCulture, $"violation {id} {rest}");
}
