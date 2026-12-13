namespace Tenet.Core.Checks;

/// <summary>Who reads a failure message (SPEC.md §4.3): the model in an agent hook, or a developer at pre-commit and in <c>tenet check</c>.</summary>
public enum FailureAudience
{
    /// <summary>The model, through an agent hook; never shown the <c>False alarm?</c> line.</summary>
    Model,

    /// <summary>A developer, at pre-commit and in <c>tenet check</c>; each block ends with the <c>False alarm?</c> line.</summary>
    Developer,
}
