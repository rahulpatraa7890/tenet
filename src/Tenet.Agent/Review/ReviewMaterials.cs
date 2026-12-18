using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Review;

/// <summary>A candidate's corrections (for a learned one, its cluster's, oldest first) and its examples (SPEC.md §7.7).</summary>
public sealed record ReviewMaterial(IReadOnlyList<Correction> Corrections, CandidateExamples Examples);

/// <summary>
/// Reads what review shows and checks of a candidate: a learned candidate's corrections, and the examples of every
/// candidate (SPEC.md §7.7; DECISIONS P3-9 (n)).
/// </summary>
public sealed class ReviewMaterials
{
    private readonly ICorrectionStore corrections;

    public ReviewMaterials(ICorrectionStore corrections)
    {
        ArgumentNullException.ThrowIfNull(corrections);
        this.corrections = corrections;
    }

    /// <summary>The material of <paramref name="candidate"/>; fails with DatabaseBusy.</summary>
    public async Task<Result<ReviewMaterial>> ForAsync(RuleCandidate candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        IReadOnlyList<Correction> listed = [];
        if (candidate.ClusterId is { } clusterId)
        {
            var found = await corrections.ListByClusterAsync(clusterId, cancellationToken).ConfigureAwait(false);
            if (!found.IsSuccess)
            {
                return Result<ReviewMaterial>.Failure(found.Error);
            }

            listed = found.Value;
        }

        return Result<ReviewMaterial>.Success(new ReviewMaterial(listed, CandidateExamples.Of(candidate, listed)));
    }
}
