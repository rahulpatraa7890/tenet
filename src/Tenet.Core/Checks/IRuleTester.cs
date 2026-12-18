using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Runs one rule's test cases (SPEC.md §5.4, §6; FR-18; DECISIONS P3-3 c): the rule must hit every <c>invalid</c> case and
/// no <c>valid</c> case; when the rule has a fix, the fixed code of every <c>invalid</c> case must no longer be hit
/// (SPEC.md §7.19 step 3; FR-24). A rule or fix the check engine rejects is a problem of the outcome; any other engine
/// failure (it cannot start, times out, or fails) is the result's failure.
/// </summary>
public interface IRuleTester
{
    /// <summary>
    /// Tests <paramref name="rule"/>, with its <paramref name="fix"/> (<c>check.fix</c>; null when it has none), on the
    /// cases of <paramref name="tests"/>.
    /// </summary>
    Task<Result<RuleTestOutcome>> TestAsync(RuleCheck rule, string? fix, RuleTestFile tests, CancellationToken cancellationToken);
}
