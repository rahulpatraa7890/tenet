using Tenet.Core.Domain;

namespace Tenet.Profiles.Reports;

/// <summary>
/// What <c>tenet profiles</c> shows (SPEC.md §7.9 Details; DECISIONS W4-f T5.2-3, T5.2-4): the window in days and one
/// block per model with a break in it, in ordinal order of model name. Empty when there is no data.
/// </summary>
public sealed record ModelProfileReport(int WindowDays, IReadOnlyList<ModelProfile> Models);

/// <summary>One model's block: its rows, one per rule with a break in the window, in ordinal order of rule id (T5.2-7).</summary>
public sealed record ModelProfile(string Model, IReadOnlyList<ModelRuleProfile> Rules);
