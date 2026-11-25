namespace Tenet.Core.Time;

/// <summary>The current time, always UTC (R-CODE-10). The only way code reads the clock (R-ARCH-4).</summary>
public interface IClock
{
    /// <summary>The current time with a zero offset.</summary>
    DateTimeOffset UtcNow { get; }
}
