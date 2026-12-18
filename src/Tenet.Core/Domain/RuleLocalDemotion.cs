namespace Tenet.Core.Domain;

/// <summary>
/// A demotion applied on this machine only (SPEC.md §7.12; ARCHITECTURE.md §5): the rule's effective mode is lowered to
/// <c>DemotedTo</c> (<see cref="RuleMode.Warn"/> or <see cref="RuleMode.Shadow"/>) because its false-alarm rate over
/// <c>Sample</c> reported violations was above the limit. The rule file is not changed.
/// </summary>
public sealed record RuleLocalDemotion(string RuleId, RuleMode DemotedTo, double FalseAlarmRate, int Sample, DateTimeOffset At);
