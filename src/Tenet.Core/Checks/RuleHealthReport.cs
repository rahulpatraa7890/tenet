using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>
/// A rule that needs the developer's attention (SPEC.md §7.12): its health over the window (null when it has no warn or
/// block violation there; after a demotion, only violations since then), its local demotion if any, and whether its
/// health is poor (a false-alarm rate above <c>rules.max_false_alarm_rate</c>).
/// </summary>
public sealed record RuleHealthReport(string RuleId, RuleHealth? Health, RuleLocalDemotion? Demotion, bool PoorHealth);
