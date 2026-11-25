using Tenet.Core.Domain;

namespace Tenet.Core.Tests.Domain;

public sealed class RuleHealthTests
{
    // SPEC.md §7.12: the false-alarm kinds are kept apart in every report; the total is their sum.
    [Fact]
    public void FR17_FalseAlarms_AreTheSumOfTheKinds()
    {
        var health = new RuleHealth("no-console-log", Reported: 20, Mismatch: 1, NotWanted: 2, Suppressed: 3, Bypassed: 4,
            FalseAlarmRate: 0.5, WindowDays: 30);

        Assert.Equal(10, health.FalseAlarms);
        Assert.Equal(1, health.Mismatch);
        Assert.Equal(2, health.NotWanted);
    }
}
