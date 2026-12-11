using Tenet.Core.Checks;
using Tenet.Core.Storage;

namespace Tenet.Core.Generation;

/// <summary>
/// A rule that passed every validation step of SPEC.md §7.5: the rule part of its candidate (redacted, as stored) and
/// the check a check engine receives, which is the one validated.
/// </summary>
/// <param name="Candidate">The rule part of the candidate to store (T3.7).</param>
/// <param name="Check">The validated check.</param>
public sealed record GeneratedRule(NewCandidateRule Candidate, RuleCheck Check);
