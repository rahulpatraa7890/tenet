namespace Tenet.Core.Time;

/// <summary>The real clock; wired only in the composition root. Tests use a fake <see cref="IClock"/>.</summary>
public sealed class SystemClock : IClock
{
    /// <inheritdoc />
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
