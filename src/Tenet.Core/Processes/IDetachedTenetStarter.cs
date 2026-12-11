using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// Starts Tenet itself as a detached process that outlives the caller (R-ARCH-5; SPEC.md §6, <c>IProcessRunner</c> row;
/// DECISIONS P2-21, P2-32): the executable is always <see cref="Environment.ProcessPath"/>, never anything from a
/// repository; the child gets its own standard streams, so it never holds the caller's output open. Implemented by
/// <see cref="SystemProcessRunner"/> itself, so <c>Process.Start</c> stays in one class.
/// </summary>
public interface IDetachedTenetStarter
{
    /// <summary>
    /// Starts Tenet with <paramref name="arguments"/> in <paramref name="workingDirectory"/> and returns at once, without
    /// waiting for it; fails with ProcessStartFailed, and then nothing was started.
    /// </summary>
    Result StartDetached(IReadOnlyList<string> arguments, string workingDirectory);
}
