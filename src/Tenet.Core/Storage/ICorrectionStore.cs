using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Stores observed corrections (R-PAT-4).</summary>
public interface ICorrectionStore
{
    /// <summary>
    /// Stores a correction: true when stored, false when one with the same source and evidence ref is already stored
    /// (nothing changes; a resumed <c>learn</c> never stores a correction twice, ARCHITECTURE.md §5). Fails with
    /// KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> AddAsync(NewCorrection correction, CancellationToken cancellationToken);

    /// <summary>Returns the correction found at <paramref name="evidence"/>, or null when none is stored; fails with DatabaseBusy.</summary>
    Task<Result<Correction?>> GetAsync(EvidenceRef evidence, CancellationToken cancellationToken);

    /// <summary>The corrections that are in no cluster yet, oldest first (SPEC.md §7.4); fails with DatabaseBusy.</summary>
    Task<Result<IReadOnlyList<Correction>>> ListUnclusteredAsync(CancellationToken cancellationToken);
}
