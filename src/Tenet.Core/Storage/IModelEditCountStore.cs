using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The AI edits the model scorecard divides by (SPEC.md §7.21; FR-26; R-PAT-4).</summary>
public interface IModelEditCountStore
{
    /// <summary>
    /// The number of live AI edits per model, file and UTC day in the <paramref name="windowDays"/> days (at least 1) up to
    /// <paramref name="now"/>, ordered ordinally by model, then file, then day. Edits read from history and edits whose
    /// model is <c>unknown</c> are not counted. Fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<ModelEditCount>>> ListLiveAsync(DateTimeOffset now, int windowDays, CancellationToken cancellationToken);
}
