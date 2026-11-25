using Tenet.Core.Domain;

namespace Tenet.Core.Tests.Domain;

public sealed class RuleModeTests
{
    // SPEC.md §4.1 and §7.12: modes are ordered by strength; a local demotion moves one step down and never below
    // shadow. Later code relies on this order, so it is fixed here.
    [Fact]
    public void FR17_Modes_AreOrderedFromOffToBlock()
    {
        Assert.True(RuleMode.Off < RuleMode.Shadow);
        Assert.True(RuleMode.Shadow < RuleMode.Warn);
        Assert.True(RuleMode.Warn < RuleMode.Block);
    }

    [Fact]
    public void FR17_ThereAreExactlyFourModes()
    {
        Assert.Equal(
            [RuleMode.Off, RuleMode.Shadow, RuleMode.Warn, RuleMode.Block],
            Enum.GetValues<RuleMode>());
    }
}
