namespace Tenet.Core.Checks;

/// <summary>A rule file's <c>backtest</c> numbers (SPEC.md §5.3, §7.6).</summary>
public sealed record RuleBacktest(int PastCatches, int CurrentHits);
