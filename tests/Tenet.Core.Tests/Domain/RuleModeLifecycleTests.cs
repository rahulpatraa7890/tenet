using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Domain;

// R-PAT-8, R-SEC-7, hard rule 12: a rule's mode changes through one transition function. A developer (tenet rule mode)
// may set any other mode; Tenet on its own may only lower it. Setting the mode it already has is not a move.
public sealed class RuleModeLifecycleTests
{
    public static TheoryData<RuleMode, RuleMode> EveryChange()
    {
        var data = new TheoryData<RuleMode, RuleMode>();
        foreach (var from in Enum.GetValues<RuleMode>())
        {
            foreach (var to in Enum.GetValues<RuleMode>().Where(to => to != from))
            {
                data.Add(from, to);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryChange))]
    public void FR17_ADeveloper_MaySetAnyOtherMode(RuleMode from, RuleMode to)
    {
        var moved = RuleModeLifecycle.Transition(from, to, RuleModeActor.Developer);

        Assert.True(moved.IsSuccess);
        Assert.Equal(to, moved.Value);
    }

    [Theory]
    [MemberData(nameof(EveryChange))]
    public void FR17_Tenet_OnlyLowersAMode_AndNeverRaisesOne(RuleMode from, RuleMode to)
    {
        var moved = RuleModeLifecycle.Transition(from, to, RuleModeActor.Tenet);

        if (to < from)
        {
            Assert.Equal(to, moved.Value);
        }
        else
        {
            Assert.False(moved.IsSuccess);
            Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
        }
    }

    [Theory]
    [InlineData(RuleMode.Off, RuleModeActor.Developer)]
    [InlineData(RuleMode.Block, RuleModeActor.Developer)]
    [InlineData(RuleMode.Warn, RuleModeActor.Tenet)]
    public void FR17_TheSameMode_IsNotAMove(RuleMode mode, RuleModeActor actor)
    {
        var moved = RuleModeLifecycle.Transition(mode, mode, actor);

        Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
    }
}
