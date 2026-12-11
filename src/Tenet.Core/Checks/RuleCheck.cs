using System.Text.Json;

namespace Tenet.Core.Checks;

/// <summary>
/// The check part of one rule, as a check engine receives it (SPEC.md §5.3, §6; DECISIONS P3-2): the rule's id, its
/// ast-grep language, its repo-relative file globs, and its rule object as a JSON tree with scalar types kept.
/// </summary>
public sealed record RuleCheck(string RuleId, string Language, IReadOnlyList<string> Files, JsonElement Rule);
