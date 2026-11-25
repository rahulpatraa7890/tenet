namespace Tenet.Core.Domain;

/// <summary>How strongly a rule is applied (SPEC.md §4.1). Ordered from weakest to strongest.</summary>
public enum RuleMode
{
    /// <summary>Not run and not recorded.</summary>
    Off,

    /// <summary>Recorded, shown to nobody.</summary>
    Shadow,

    /// <summary>Shown to the model and the developer; never blocks.</summary>
    Warn,

    /// <summary>Also blocks the commit and fails CI.</summary>
    Block,
}
