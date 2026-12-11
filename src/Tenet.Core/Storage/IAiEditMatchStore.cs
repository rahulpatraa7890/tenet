using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The AI edits silent corrections compare with a commit (SPEC.md §7.2 "AI edits"; R-PAT-4).</summary>
public interface IAiEditMatchStore
{
    /// <summary>
    /// The AI edits of <paramref name="file"/> (an exact, ordinal match of the stored path) made before
    /// <paramref name="before"/> and not yet matched to a commit, each with what its edit event recorded, ordered by
    /// session and then transcript order. An edit whose event is missing or not valid JSON is left out. Fails with
    /// DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<UnmatchedAiEdit>>> ListUnmatchedAsync(string file, DateTimeOffset before, CancellationToken cancellationToken);

    /// <summary>
    /// The text written by every AI edit (any file, any session) made before <paramref name="before"/>, in id order
    /// (SPEC.md §7.2 <c>AiAuthoredFilter</c>); fails with DatabaseBusy.
    /// </summary>
    Task<Result<IReadOnlyList<AiWrittenText>>> ListWrittenBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken);
}
