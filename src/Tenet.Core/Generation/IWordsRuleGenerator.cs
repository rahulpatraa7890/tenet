using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Generation;

/// <summary>
/// Turns a rule stated in words and its confirmed examples into a validated check (SPEC.md §7.5, §7.17 step 4; FR-22;
/// DECISIONS P3-11 e, f): C3 names the rule, C4 writes the check, the validation ladder runs on every confirmed
/// example, with bounded retries. It stores nothing and never approves a rule (AGENTS.md rule 12).
/// </summary>
public interface IWordsRuleGenerator
{
    /// <summary>
    /// The generated rule of <paramref name="statement"/>, or the reason none could be written. Stops with
    /// LlmBudgetUsedUp, Timeout, LlmRequestFailed, DatabaseBusy or a check-engine failure other than RuleInvalid.
    /// </summary>
    Task<Result<WordsRuleGeneration>> GenerateAsync(Redacted<string> statement, WordsExamples confirmed, CancellationToken cancellationToken);
}
