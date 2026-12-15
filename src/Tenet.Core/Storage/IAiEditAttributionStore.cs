using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The AI edits a violation's line is matched against (SPEC.md §7.9 Details; R-PAT-4).</summary>
public interface IAiEditAttributionStore
{
    /// <summary>
    /// The AI edits of <paramref name="file"/> (an exact, ordinal match of the stored path) from any session, live or
    /// history, newest first (by time, then the later stored first), at most <paramref name="limit"/> of them (at least
    /// 1). Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<AiEdit>>> ListNewestByFileAsync(string file, int limit, CancellationToken cancellationToken);
}
