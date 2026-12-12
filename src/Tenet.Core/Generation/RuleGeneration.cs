namespace Tenet.Core.Generation;

/// <summary>
/// The result of generating a rule for one cluster (SPEC.md §7.5): the generated rule, or none when the cluster was
/// closed as <c>not_expressible</c>.
/// </summary>
/// <param name="Rule">The generated rule, or null for not_expressible.</param>
public sealed record RuleGeneration(GeneratedRule? Rule)
{
    /// <summary>No rule: the cluster was closed as <c>not_expressible</c>.</summary>
    public static RuleGeneration NotExpressible { get; } = new((GeneratedRule?)null);

    /// <summary>True when no rule could be written.</summary>
    public bool IsNotExpressible => Rule is null;
}
