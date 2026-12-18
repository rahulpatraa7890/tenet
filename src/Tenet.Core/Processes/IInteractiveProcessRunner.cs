using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// Runs a program the developer named, such as <c>$EDITOR</c> (SPEC.md §6, §7.7; DECISIONS P3-9 (j)), with the terminal's
/// own standard streams: nothing is redirected or captured, so a terminal editor can draw and read keys. The arguments
/// are passed as a list, never through a shell (R-AOT-5). There is no time limit (the developer works in it as long as
/// they like); cancellation kills the process and its descendants. Implemented by <see cref="SystemProcessRunner"/>
/// itself, so <c>Process.Start</c> stays in one class.
/// </summary>
public interface IInteractiveProcessRunner
{
    /// <summary>
    /// Runs <paramref name="fileName"/> with <paramref name="arguments"/> to completion and returns its exit code; fails with
    /// ProcessStartFailed when it cannot be started.
    /// </summary>
    Task<Result<int>> RunInteractiveAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}
