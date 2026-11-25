using Tenet.Core.Domain;

namespace Tenet.Core.Config;

/// <summary>The <c>rules</c> section of the repo config (SPEC.md §5.2).</summary>
/// <param name="InitialMode">Mode of a newly approved rule: shadow, warn or block.</param>
/// <param name="HealthWindowDays">Days of history used for rule health (SPEC.md §7.12).</param>
/// <param name="HealthMinSample">Violations needed before rule health is judged.</param>
/// <param name="MaxFalseAlarmRate">False-alarm rate, from 0 to 1, above which a rule is unhealthy.</param>
public sealed record RulesConfig(
    RuleMode InitialMode,
    int HealthWindowDays,
    int HealthMinSample,
    double MaxFalseAlarmRate);
