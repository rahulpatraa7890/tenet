namespace Tenet.Agent.Generation;

/// <summary>
/// One candidate example (SPEC.md §7.5): code the rule must hit (a correction's <c>before</c>) or must not hit (its
/// <c>after</c>), with the label the model saw it under (<c>before_1</c>), so a failure reason names it without its text.
/// </summary>
/// <param name="Label">The example's data-section label.</param>
/// <param name="Code">The whole code, not cut.</param>
/// <param name="MustHit">True for an invalid example (a <c>before</c>).</param>
internal sealed record RuleExample(string Label, string Code, bool MustHit);
