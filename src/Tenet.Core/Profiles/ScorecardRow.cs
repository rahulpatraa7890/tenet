namespace Tenet.Core.Profiles;

/// <summary>
/// One model's live AI edits and breaks; <c>Rate</c> is null when there are too few AI edits ("not enough data").
/// </summary>
public sealed record ScorecardRow(string Model, int Edits, int Breaks, ScorecardRate? Rate);
