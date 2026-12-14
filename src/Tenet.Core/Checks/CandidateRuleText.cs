namespace Tenet.Core.Checks;

/// <summary>
/// The rule fields of a generated candidate, before they are checked against SPEC.md §5.3 (DECISIONS P3-5 c): the rule
/// id, summary, rationale, language, file globs, the ast-grep rule object as YAML text, the message and, when there is
/// one, the fix (<c>check.fix</c>, SPEC.md §7.19). Values are the redacted text the caller will store (DECISIONS P3-4 g).
/// </summary>
public sealed record CandidateRuleText(
    string RuleId,
    string Summary,
    string Rationale,
    string Language,
    IReadOnlyList<string> Files,
    string RuleYaml,
    string Message,
    string? Fix = null);
