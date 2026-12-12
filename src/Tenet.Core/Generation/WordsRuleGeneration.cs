namespace Tenet.Core.Generation;

/// <summary>
/// The result of generating the check of a rule stated in words (SPEC.md §7.5, §7.17 step 4): the generated rule, or the
/// reason no check could be written, in Tenet's own words.
/// </summary>
/// <param name="Rule">The generated rule, or null.</param>
/// <param name="Reason">Why no check could be written; null when <paramref name="Rule"/> is set.</param>
public sealed record WordsRuleGeneration(GeneratedRule? Rule, string? Reason);
