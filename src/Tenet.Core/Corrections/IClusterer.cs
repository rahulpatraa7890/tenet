using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Corrections;

/// <summary>Assigns corrections to clusters (SPEC.md §6, §7.4; FR-6). It never moves a cluster past proposed.</summary>
public interface IClusterer
{
    /// <summary>
    /// Puts the stored <paramref name="correction"/> into an open or proposed cluster of its language, or starts a new
    /// one. Fails with LlmBudgetUsedUp, LlmRefused, Timeout, LlmRequestFailed, KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<ClusterJoin>> AssignAsync(Correction correction, CancellationToken cancellationToken);

    /// <summary>
    /// Assigns every correction that is in no cluster yet, oldest first (SPEC.md §7.4; DECISIONS P2-31): a used-up
    /// budget ends the run cleanly, a refused output skips that correction, and any other failure stops the run.
    /// </summary>
    Task<Result<ClusteringRun>> AssignUnclusteredAsync(CancellationToken cancellationToken);
}
