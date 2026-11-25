using Tenet.Core.Time;

namespace Tenet.Core.Tests.Time;

public sealed class SystemClockTests
{
    // R-CODE-10: time is UTC. This is the one test that reads the real clock: it tests the real clock's wrapper.
    [Fact]
    public void UtcNow_IsUtc()
    {
        IClock clock = new SystemClock();

        Assert.Equal(TimeSpan.Zero, clock.UtcNow.Offset);
    }

    [Fact]
    public void UtcNow_IsTheCurrentTime()
    {
        IClock clock = new SystemClock();

        var before = DateTimeOffset.UtcNow;
        var now = clock.UtcNow;
        var after = DateTimeOffset.UtcNow;

        Assert.InRange(now, before, after);
    }
}
