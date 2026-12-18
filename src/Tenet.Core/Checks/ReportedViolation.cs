using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>
/// A warn or block violation to show (SPEC.md §4.1, §4.3): what the failure message renders, with the hit's concrete
/// replacement, redacted, when its rule has a fix (<see cref="FailureMessageItem.Fix"/>), and its effective mode.
/// </summary>
public sealed record ReportedViolation(FailureMessageItem Item, RuleMode Mode);
