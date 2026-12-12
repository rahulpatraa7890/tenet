using Tenet.Core.Results;

namespace Tenet.Core.Generation;

/// <summary>
/// Writes the examples of a rule stated in words (call C6; SPEC.md §7.17 step 2, §9; DECISIONS P3-11 d): the language,
/// file globs and up to five invalid and five valid examples; the developer's own examples are kept as they are.
/// </summary>
public interface IRuleExampleWriter
{
    /// <summary>
    /// The proposed examples of <paramref name="request"/>. Fails with LlmRefused when the output was invalid three times,
    /// and with LlmBudgetUsedUp, Timeout, LlmRequestFailed or DatabaseBusy.
    /// </summary>
    Task<Result<WordsExamples>> WriteAsync(WordsRuleRequest request, CancellationToken cancellationToken);
}
