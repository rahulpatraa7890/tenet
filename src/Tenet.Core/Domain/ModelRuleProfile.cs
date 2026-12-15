namespace Tenet.Core.Domain;

/// <summary>
/// One model's numbers for one rule over the profile window (SPEC.md §7.9; DECISIONS W4-f T5.2-2): <c>Breaks</c> is the
/// number of distinct (file, content hash) breaks, <c>Fixes</c> the number of them whose newest violation is fixed, and
/// <c>LastSeen</c> the time of the newest violation among them. <c>Model</c> is the stored, redacted model name, never
/// <c>unknown</c>.
/// </summary>
public sealed record ModelRuleProfile(string Model, string RuleId, int Breaks, int Fixes, DateTimeOffset LastSeen);
