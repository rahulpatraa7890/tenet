using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// One check run (SPEC.md §6, §7.8; Pipeline): the rules' effective modes, one engine run, the hit filters, the recording
/// of violations, fixed detection and, when asked, unused suppressions. It reports from the hits left after filtering,
/// never from a stored status (DECISIONS W4-f T4.3-3). An engine, file or database failure is the result's failure,
/// handled by the caller as SPEC.md §4 says: a hook fails open, CI fails closed.
/// </summary>
public interface ICheckRunner
{
    /// <summary>Runs <paramref name="request"/>'s rules on its files and records what they find.</summary>
    Task<Result<CheckRunResult>> RunAsync(CheckRunRequest request, CancellationToken cancellationToken);
}
