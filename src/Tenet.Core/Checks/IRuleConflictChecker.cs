using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Finds the approved rules that a candidate's valid examples break (SPEC.md §7.7; DECISIONS P3-8). Runs the rule files
/// that load, with mode <c>shadow</c>, <c>warn</c> or <c>block</c> and the candidate's language, once on each valid example;
/// their file globs are ignored. A failure of the rules folder or of the check engine is returned, and approval is refused.
/// </summary>
public interface IRuleConflictChecker
{
    /// <summary>
    /// The conflicts of a candidate in <paramref name="language"/> whose valid examples are <paramref name="validExamples"/>,
    /// sorted by example, line and rule id. No valid example means no conflict; a language that is not a canonical ast-grep
    /// name is <see cref="ErrorCode.RuleInvalid"/>.
    /// </summary>
    Task<Result<IReadOnlyList<RuleConflict>>> FindAsync(
        string language,
        IReadOnlyList<Redacted<string>> validExamples,
        CancellationToken cancellationToken);
}
