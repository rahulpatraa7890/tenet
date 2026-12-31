using Tenet.Core.Checks;

namespace Tenet.Checks.Fixes;

/// <summary>
/// One rule's fix to make in one file (SPEC.md §7.19 step 5): the rule's check, its <c>check.fix</c> template, and the
/// 1-based lines of the hits <c>tenet fix</c> selected there (changed lines or the whole named file, not suppressed, not
/// marked wrong). Only replacements that start on one of these lines are made.
/// </summary>
public sealed record FixTarget(RuleCheck Check, string Fix, IReadOnlySet<int> Lines);
