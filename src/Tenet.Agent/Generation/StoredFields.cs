using Tenet.Core.Checks;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Agent.Generation;

/// <summary>
/// C3's fields as they are stored: redacted (R-SEC-1), so the values validated are the values stored (DECISIONS P3-4 g).
/// The rule id and language are plain keys, checked by format.
/// </summary>
internal sealed record StoredFields(
    string RuleId,
    Redacted<string> Summary,
    Redacted<string> Rationale,
    string Language,
    IReadOnlyList<Redacted<string>> Files,
    Redacted<string> Message)
{
    public static StoredFields Of(C3Output output, IRedactor redactor) => new(
        output.Id,
        redactor.Redact(output.Summary),
        redactor.Redact(output.Rationale),
        output.Language,
        [.. output.FilesGlobs.Select(redactor.Redact)],
        redactor.Redact(output.Message));

    /// <summary>
    /// C3's texts of a rule from words, with the confirmed <paramref name="language"/> and <paramref name="files"/>: C3's
    /// own language and globs are ignored (SPEC.md §7.17 step 4; DECISIONS P3-11 e).
    /// </summary>
    public static StoredFields OfWords(C3Output output, string language, IReadOnlyList<Redacted<string>> files, IRedactor redactor) => new(
        output.Id,
        redactor.Redact(output.Summary),
        redactor.Redact(output.Rationale),
        language,
        files,
        redactor.Redact(output.Message));

    /// <summary>
    /// The fields with <paramref name="ruleYaml"/> as the rule object and <paramref name="fix"/> as the fix (null for
    /// none), for <see cref="ICandidateRuleParser"/>.
    /// </summary>
    public CandidateRuleText Candidate(string ruleYaml, string? fix = null) => new(
        RuleId, Summary.Value, Rationale.Value, Language, [.. Files.Select(file => file.Value)], ruleYaml, Message.Value, fix);

    /// <summary>
    /// The rule part of a candidate with <paramref name="checkBody"/> as its check body, and either a validated
    /// <paramref name="fix"/> or the reason a fix was dropped, never both (SPEC.md §7.19 step 2; DECISIONS P3-4).
    /// </summary>
    public NewCandidateRule Rule(Redacted<string> checkBody, Redacted<string>? fix, Redacted<string>? fixRejectedReason) =>
        new(RuleId, Summary, Rationale, Language, Files, checkBody, fix, fixRejectedReason, Message);
}
