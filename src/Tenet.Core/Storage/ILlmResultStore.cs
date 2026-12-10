using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The cache of validated LLM outputs, <c>llm_results</c> (SPEC.md §9.1 item 2; R-PAT-4).</summary>
public interface ILlmResultStore
{
    /// <summary>The stored output JSON for <paramref name="key"/>, or null on a miss; fails with KeyFormatInvalid or DatabaseBusy.</summary>
    Task<Result<string?>> GetAsync(LlmResultKey key, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a validated output: true when stored, false when the key is already stored (the first output is kept).
    /// Fails with KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    Task<Result<bool>> AddAsync(NewLlmResult result, CancellationToken cancellationToken);
}
