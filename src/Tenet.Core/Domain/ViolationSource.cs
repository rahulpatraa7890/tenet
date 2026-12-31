namespace Tenet.Core.Domain;

/// <summary>The enforcement point that recorded a violation (SPEC.md §7.8 step 6; DECISIONS W4-d).</summary>
public enum ViolationSource
{
    /// <summary>An AI tool's hook after an edit.</summary>
    Hook,

    /// <summary>The git pre-commit hook.</summary>
    PreCommit,

    /// <summary><c>tenet check --ci</c>.</summary>
    Ci,

    /// <summary>A plain <c>tenet check</c>, without <c>--ci</c>.</summary>
    Check,
}
