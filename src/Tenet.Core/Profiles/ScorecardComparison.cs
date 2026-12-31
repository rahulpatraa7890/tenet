namespace Tenet.Core.Profiles;

/// <summary>
/// Two models with enough covered AI edits each, compared on those over all rules (SPEC.md §7.21). When <c>IsClear</c>,
/// fewer breaks per AI edit were recorded for <c>First</c> than for <c>Second</c>: their intervals do not overlap.
/// Otherwise the difference is not clear and the two are in ordinal order.
/// </summary>
public sealed record ScorecardComparison(string First, string Second, bool IsClear);
