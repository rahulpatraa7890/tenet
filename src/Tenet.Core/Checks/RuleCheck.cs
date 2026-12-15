using System.Text.Json;

namespace Tenet.Core.Checks;

/// <summary>
/// The check part of one rule, as a check engine receives it (SPEC.md §5.3, §6; DECISIONS P3-2): the rule's id, its
/// ast-grep language, its repo-relative file globs, and its rule object as a JSON tree with scalar types kept.
/// <c>Fix</c> is the rule's <c>check.fix</c> template; only the check runner sets it, so that each hit carries its
/// concrete replacement (SPEC.md §7.8 step 2; DECISIONS T4.3-6); every other caller leaves it null.
/// </summary>
public sealed record RuleCheck(string RuleId, string Language, IReadOnlyList<string> Files, JsonElement Rule, string? Fix = null);
