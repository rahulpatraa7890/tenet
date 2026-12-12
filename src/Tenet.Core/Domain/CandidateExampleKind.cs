namespace Tenet.Core.Domain;

/// <summary>Whether a candidate example is code the rule must hit or must not hit (SPEC.md §7.5).</summary>
public enum CandidateExampleKind
{
    /// <summary>Code that breaks the rule: the rule must hit it.</summary>
    Invalid,

    /// <summary>Code that follows the rule: the rule must not hit it.</summary>
    Valid,
}
