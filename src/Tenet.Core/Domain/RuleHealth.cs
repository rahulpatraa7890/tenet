namespace Tenet.Core.Domain;

/// <summary>
/// A rule's false-alarm numbers over a recent window (SPEC.md §7.12). The kinds are kept apart in every report:
/// <c>Mismatch</c> (the pattern matched wrongly), <c>NotWanted</c> (the rule is not wanted there), <c>Suppressed</c> and
/// <c>Bypassed</c>. <c>FalseAlarmRate</c> is null when fewer than the minimum sample of violations were reported.
/// </summary>
public sealed record RuleHealth(
    string RuleId,
    int Reported,
    int Mismatch,
    int NotWanted,
    int Suppressed,
    int Bypassed,
    double? FalseAlarmRate,
    int WindowDays)
{
    /// <summary>All false alarms: the sum of the four kinds.</summary>
    public int FalseAlarms => Mismatch + NotWanted + Suppressed + Bypassed;
}
