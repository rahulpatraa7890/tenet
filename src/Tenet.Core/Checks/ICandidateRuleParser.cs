using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Checks a generated candidate's rule fields against the field and data-only rules of a rule file (SPEC.md §5.3, §6,
/// §7.5 step 2; DECISIONS P3-5 c), outside a rule file, and returns the check part a check engine receives. A refused
/// candidate is <see cref="ErrorCode.RuleInvalid"/> with a reason that never echoes a value (R-ERR-5).
/// </summary>
public interface ICandidateRuleParser
{
    /// <summary>The candidate's <see cref="RuleCheck"/>, or RuleInvalid with the first problem found.</summary>
    Result<RuleCheck> Parse(CandidateRuleText candidate);
}
