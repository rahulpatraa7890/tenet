namespace Tenet.Core.Profiles;

/// <summary>Breaks per 100 AI edits with the ends of its 95 % interval, on the same scale (SPEC.md §7.21).</summary>
public sealed record ScorecardRate(double Per100, double Low, double High);
