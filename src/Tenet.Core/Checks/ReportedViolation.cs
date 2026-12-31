using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>
/// A warn or block violation to show (SPEC.md §4.1, §4.3): what the failure message renders, its effective mode, and the
/// hit's concrete replacement when its rule has a fix (<see cref="Hit.Replacement"/>; null otherwise), not yet redacted.
/// </summary>
public sealed record ReportedViolation(FailureMessageItem Item, RuleMode Mode, string? Replacement);
