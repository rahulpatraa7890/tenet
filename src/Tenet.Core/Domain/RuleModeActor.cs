namespace Tenet.Core.Domain;

/// <summary>Who changes a rule's mode (R-PAT-8, R-SEC-7): only a developer may raise it.</summary>
public enum RuleModeActor
{
    /// <summary>A developer's explicit action: <c>tenet rule mode</c>, or writing a demotion in <c>tenet review</c>.</summary>
    Developer,

    /// <summary>Tenet on its own, such as a local demotion after poor health (SPEC.md §7.12).</summary>
    Tenet,
}
