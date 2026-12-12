namespace Tenet.Agent.Generation;

/// <summary>
/// One correction as the fix validation sees it (SPEC.md §7.19 step 2): its <c>before</c> (an invalid example), and its
/// <c>after</c>, which the fixed <c>before</c> must equal, or null when the correction has none.
/// </summary>
/// <param name="Before">The correction's before, with its label.</param>
/// <param name="After">The correction's after, with its label, or null.</param>
internal sealed record FixExample(RuleExample Before, RuleExample? After);
