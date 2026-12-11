using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Domain;

// R-PAT-8 (DECISIONS P3-4 d): a rule candidate moves only proposed → approved or proposed → rejected, through one
// transition function; any other move is an error.
public sealed class RuleCandidateLifecycleTests
{
    [Theory]
    [InlineData(RuleCandidateStatus.Proposed, RuleCandidateStatus.Approved)]
    [InlineData(RuleCandidateStatus.Proposed, RuleCandidateStatus.Rejected)]
    public void FR09_TheLifecycleSteps_AreAllowed(RuleCandidateStatus from, RuleCandidateStatus to)
    {
        var moved = RuleCandidateLifecycle.Transition(from, to);

        Assert.True(moved.IsSuccess);
        Assert.Equal(to, moved.Value);
    }

    [Theory]
    [InlineData(RuleCandidateStatus.Proposed, RuleCandidateStatus.Proposed)]
    [InlineData(RuleCandidateStatus.Approved, RuleCandidateStatus.Proposed)]
    [InlineData(RuleCandidateStatus.Approved, RuleCandidateStatus.Approved)]
    [InlineData(RuleCandidateStatus.Approved, RuleCandidateStatus.Rejected)]
    [InlineData(RuleCandidateStatus.Rejected, RuleCandidateStatus.Proposed)]
    [InlineData(RuleCandidateStatus.Rejected, RuleCandidateStatus.Approved)]
    [InlineData(RuleCandidateStatus.Rejected, RuleCandidateStatus.Rejected)]
    public void FR09_AnyOtherMove_IsAnError(RuleCandidateStatus from, RuleCandidateStatus to)
    {
        var moved = RuleCandidateLifecycle.Transition(from, to);

        Assert.False(moved.IsSuccess);
        Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
    }
}
