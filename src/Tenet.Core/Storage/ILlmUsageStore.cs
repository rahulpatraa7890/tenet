using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The usage record of LLM calls, <c>llm_usage</c> (SPEC.md §9.1 item 3; R-PAT-4).</summary>
public interface ILlmUsageStore
{
    /// <summary>Adds one usage row; fails with KeyFormatInvalid or DatabaseBusy.</summary>
    Task<Result<bool>> AddAsync(NewLlmUsage usage, CancellationToken cancellationToken);
}
