using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Domain;

// R-PAT-8 (DECISIONS W4-d T4.1 (3)): a violation moves open → fixed / wrong / not_wanted / suppressed / bypassed and
// fixed → wrong / not_wanted / open (the hit came back; owner decision 2026-12-14), and suppressed → open and
// bypassed → open (the comment was removed, or a later commit was made without TENET_BYPASS; DECISIONS W4-f T4.3-3),
// through one transition function;
// a new one starts as open or suppressed; any other move, including marking a wrong violation again, is an error.
public sealed class ViolationLifecycleTests
{
    [Theory]
    [InlineData(ViolationStatus.Open, ViolationStatus.Fixed)]
    [InlineData(ViolationStatus.Open, ViolationStatus.Wrong)]
    [InlineData(ViolationStatus.Open, ViolationStatus.NotWanted)]
    [InlineData(ViolationStatus.Open, ViolationStatus.Suppressed)]
    [InlineData(ViolationStatus.Open, ViolationStatus.Bypassed)]
    [InlineData(ViolationStatus.Fixed, ViolationStatus.Wrong)]
    [InlineData(ViolationStatus.Fixed, ViolationStatus.NotWanted)]
    [InlineData(ViolationStatus.Fixed, ViolationStatus.Open)]
    [InlineData(ViolationStatus.Suppressed, ViolationStatus.Open)]
    [InlineData(ViolationStatus.Bypassed, ViolationStatus.Open)]
    public void FR12_TheLifecycleSteps_AreAllowed(ViolationStatus from, ViolationStatus to)
    {
        var moved = ViolationLifecycle.Transition(from, to);

        Assert.True(moved.IsSuccess);
        Assert.Equal(to, moved.Value);
    }

    public static TheoryData<ViolationStatus, ViolationStatus> OtherMoves()
    {
        var allowed = new HashSet<(ViolationStatus, ViolationStatus)>
        {
            (ViolationStatus.Open, ViolationStatus.Fixed),
            (ViolationStatus.Open, ViolationStatus.Wrong),
            (ViolationStatus.Open, ViolationStatus.NotWanted),
            (ViolationStatus.Open, ViolationStatus.Suppressed),
            (ViolationStatus.Open, ViolationStatus.Bypassed),
            (ViolationStatus.Fixed, ViolationStatus.Wrong),
            (ViolationStatus.Fixed, ViolationStatus.NotWanted),
            (ViolationStatus.Fixed, ViolationStatus.Open),
            (ViolationStatus.Suppressed, ViolationStatus.Open),
            (ViolationStatus.Bypassed, ViolationStatus.Open),
        };
        var data = new TheoryData<ViolationStatus, ViolationStatus>();
        foreach (var from in Enum.GetValues<ViolationStatus>())
        {
            foreach (var to in Enum.GetValues<ViolationStatus>().Where(to => !allowed.Contains((from, to))))
            {
                data.Add(from, to);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(OtherMoves))]
    public void FR12_AnyOtherMove_IsAnError(ViolationStatus from, ViolationStatus to)
    {
        var moved = ViolationLifecycle.Transition(from, to);

        Assert.False(moved.IsSuccess);
        Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
    }

    [Fact]
    public void FR12_MarkingAWrongViolationAgain_IsAnError()
    {
        Assert.Equal(ErrorCode.TransitionNotAllowed, ViolationLifecycle.Transition(ViolationStatus.Wrong, ViolationStatus.Wrong).Error.Code);
        Assert.Equal(ErrorCode.TransitionNotAllowed, ViolationLifecycle.Transition(ViolationStatus.Wrong, ViolationStatus.NotWanted).Error.Code);
    }

    [Theory]
    [InlineData(ViolationStatus.Open)]
    [InlineData(ViolationStatus.Suppressed)]
    public void FR10_ANewViolation_StartsOpenOrSuppressed(ViolationStatus status)
    {
        var started = ViolationLifecycle.Start(status);

        Assert.True(started.IsSuccess);
        Assert.Equal(status, started.Value);
    }

    [Theory]
    [InlineData(ViolationStatus.Fixed)]
    [InlineData(ViolationStatus.Wrong)]
    [InlineData(ViolationStatus.NotWanted)]
    [InlineData(ViolationStatus.Bypassed)]
    public void FR10_ANewViolation_CannotStartInAnyOtherStatus(ViolationStatus status)
    {
        var started = ViolationLifecycle.Start(status);

        Assert.False(started.IsSuccess);
        Assert.Equal(ErrorCode.TransitionNotAllowed, started.Error.Code);
    }
}
