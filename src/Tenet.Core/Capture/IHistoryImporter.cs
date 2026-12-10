using Tenet.Core.Results;

namespace Tenet.Core.Capture;

/// <summary>
/// Finds and ingests the existing Claude Code transcripts and the recent commits of a repository (SPEC.md §6, §7.18;
/// <c>tenet sync --history</c>, FR-23). Transcripts are untrusted data, read with the limits of SPEC.md §7.18.
/// </summary>
public interface IHistoryImporter
{
    /// <summary>
    /// Imports the history of the repository at <paramref name="repoRoot"/>. A second run stores nothing new. Fails with
    /// DatabaseBusy or the git error; a transcript that cannot be read or does not belong to the repository is skipped.
    /// </summary>
    Task<Result<HistoryReport>> ImportAsync(string repoRoot, CancellationToken cancellationToken);
}
