namespace Tenet.Core.Domain;

/// <summary>The enforcement point that recorded a violation.</summary>
public enum ViolationSource
{
    /// <summary>An AI tool's hook after an edit.</summary>
    Hook,

    /// <summary>The git pre-commit hook.</summary>
    PreCommit,

    /// <summary><c>tenet check --ci</c>.</summary>
    Ci,
}
