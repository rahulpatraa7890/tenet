using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Domain;

// R-PAT-8: a cluster moves open → proposed → closed through one transition function; any other move is an error.
public sealed class ClusterLifecycleTests
{
    [Theory]
    [InlineData(ClusterStatus.Open, ClusterStatus.Proposed)]
    [InlineData(ClusterStatus.Proposed, ClusterStatus.Closed)]
    public void FR06_TheLifecycleSteps_AreAllowed(ClusterStatus from, ClusterStatus to)
    {
        var moved = ClusterLifecycle.Transition(from, to);

        Assert.True(moved.IsSuccess);
        Assert.Equal(to, moved.Value);
    }

    [Theory]
    [InlineData(ClusterStatus.Open, ClusterStatus.Open)]
    [InlineData(ClusterStatus.Open, ClusterStatus.Closed)]
    [InlineData(ClusterStatus.Proposed, ClusterStatus.Open)]
    [InlineData(ClusterStatus.Proposed, ClusterStatus.Proposed)]
    [InlineData(ClusterStatus.Closed, ClusterStatus.Open)]
    [InlineData(ClusterStatus.Closed, ClusterStatus.Proposed)]
    [InlineData(ClusterStatus.Closed, ClusterStatus.Closed)]
    public void FR06_AnyOtherMove_IsAnError(ClusterStatus from, ClusterStatus to)
    {
        var moved = ClusterLifecycle.Transition(from, to);

        Assert.False(moved.IsSuccess);
        Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
    }
}
