namespace Tenet.Core.Domain;

/// <summary>
/// A rule's false-alarm rate over a recent window (SPEC.md §7.12). <c>FalseAlarmRate</c> is null when fewer than the
/// minimum sample of violations were reported.
/// </summary>
public sealed record RuleHealth(
    string RuleId,
    int Reported,
    int FalseAlarms,
    double? FalseAlarmRate,
    int WindowDays);
