namespace Tenet.Core.Profiles;

/// <summary>
/// Two models with enough AI edits each, compared over all rules (SPEC.md §7.21). When <c>IsClear</c>, <c>First</c>
/// breaks rules less often than <c>Second</c>: their intervals do not overlap. Otherwise the difference is not clear and
/// the two are in ordinal order.
/// </summary>
public sealed record ScorecardComparison(string First, string Second, bool IsClear);
