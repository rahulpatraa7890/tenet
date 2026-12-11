using Tenet.Core.Corrections;

namespace Tenet.Agent.Corrections.NoiseFilters;

/// <summary>
/// Drops a hunk of a commit whose <c>patch_id</c> another commit already had scanned, so an amended or rebased copy gives
/// no second correction (SPEC.md §7.2; DECISIONS P2-3).
/// </summary>
public sealed class DuplicatePatchFilter : INoiseFilter
{
    /// <inheritdoc/>
    public bool Drops(CandidateHunk hunk) => hunk.PatchAlreadyScanned;
}
