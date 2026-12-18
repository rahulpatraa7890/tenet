namespace Tenet.Core.Domain;

/// <summary>
/// One place where a rule matches code. <c>Line</c> is 1-based; <c>File</c> is repo-relative with forward slashes.
/// <c>Replacement</c> is the engine's concrete fix for this hit, set only when the rule was run with its <c>check.fix</c>
/// (SPEC.md §6, §7.8 step 2; DECISIONS W4-f T4.15-1, T4.3-6); it is repository-derived code, redacted and escaped before
/// it is shown (SPEC.md §4.3).
/// </summary>
public sealed record Hit(string RuleId, string File, int Line, string? Replacement = null);
