using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>A warn or block violation to show (SPEC.md §4.1, §4.3): what the failure message renders, and its effective mode.</summary>
public sealed record ReportedViolation(FailureMessageItem Item, RuleMode Mode);
