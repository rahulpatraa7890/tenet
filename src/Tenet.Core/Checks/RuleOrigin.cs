namespace Tenet.Core.Checks;

/// <summary>One entry of a rule file's <c>learned_from</c> list (SPEC.md §5.3): where the rule came from.</summary>
public abstract record RuleOrigin
{
    /// <summary>The entry's <c>kind</c> as the rule file writes it, for example <c>silent_git</c>.</summary>
    public abstract string Kind { get; }
}
