using Tenet.Core.Time;

namespace Tenet.Core.Tests.Storage;

/// <summary>A clock the test sets by hand (R-TEST-4: tests never read the real clock).</summary>
internal sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
}
