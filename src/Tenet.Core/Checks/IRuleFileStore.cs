using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Loads, validates and saves the rule files <c>.tenet/rules/&lt;id&gt;.yml</c> (SPEC.md §5.3, §6; Repository, R-PAT-4).
/// Rule files are untrusted data (FR-19, R-SEC-11): a file that is not exactly the format of §5.3 is not loaded.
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
}
