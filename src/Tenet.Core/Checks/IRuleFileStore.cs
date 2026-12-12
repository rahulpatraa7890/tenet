using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Loads, validates and saves the rule files <c>.tenet/rules/&lt;id&gt;.yml</c> and the rule test files
/// <c>.tenet/rules/tests/&lt;id&gt;.test.yml</c> (SPEC.md §5.3, §5.4, §6; Repository, R-PAT-4). Both are untrusted data
/// (FR-19, R-SEC-11): a file that is not exactly its format is not loaded.
/// </summary>
public interface IRuleFileStore
{
    /// <summary>
    /// Every rule file: the rules that load and one error per file that does not. A problem with the folder itself (a
    /// link, more than 500 rule files) is a failure, and then no rule loads. No rules folder means no rules.
    /// </summary>
    Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="rule"/> to its file as a whole-file write (SPEC.md §5.7), the fields in the order of §5.3.
    /// A rule that would not load again is refused and nothing is written.
    /// </summary>
    Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken);

    /// <summary>The test file of the rule <paramref name="ruleId"/>, or null when it does not exist (SPEC.md §5.4).</summary>
    Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken);

    /// <summary>
    /// Every rule test file: those that load and one failure per file that does not. A problem with the folder itself (a
    /// link, more than 500 test files) is a failure, and then no test file loads. No tests folder means no test files.
    /// </summary>
    Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Writes the test file of the rule <paramref name="ruleId"/> as a whole-file write (SPEC.md §5.4, §5.7). The cases
    /// were redacted (§8); a file that would not load again as exactly these cases is refused and nothing is written.
    /// </summary>
    Task<Result> SaveTestsAsync(
        string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken);
}
