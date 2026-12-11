using Tenet.Core.Results;

namespace Tenet.Core.Corrections;

/// <summary>Finds and stores corrections of one source (SPEC.md §7.2, §7.3; R-PAT-1 Strategy).</summary>
public interface ICorrectionDetector
{
    /// <summary>
    /// Processes everything not yet processed and stores the corrections it finds; returns how many were newly stored.
    /// A correction found again is not stored twice (ARCHITECTURE.md §5).
    /// </summary>
    Task<Result<int>> DetectAsync(CancellationToken cancellationToken);
}
