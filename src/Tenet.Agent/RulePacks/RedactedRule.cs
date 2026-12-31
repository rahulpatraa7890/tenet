using Tenet.Agent.Generation;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Agent.RulePacks;

/// <summary>
/// A pack rule with every text, glob, case and the rule object redacted (R-SEC-1; DECISIONS P3-4 g), so the rule that is
/// validated is the rule that is stored. Its cases are the candidate examples, named <c>invalid case &lt;n&gt;</c> and
/// <c>valid case &lt;n&gt;</c> (DECISIONS P3-13 (9)); every case counts as shown, so a reason may name it.
/// </summary>
internal sealed record RedactedRule(
    string Id,
    Redacted<string> Summary,
    Redacted<string> Rationale,
    string Language,
    IReadOnlyList<Redacted<string>> Files,
    Redacted<string> CheckBody,
    Redacted<string>? Fix,
    Redacted<string> Message,
    IReadOnlyList<Redacted<string>> InvalidCases,
    IReadOnlyList<Redacted<string>> ValidCases)
{
    public static RedactedRule Of(PackedRule rule, IRedactor redactor) => new(
        rule.Id,
        redactor.Redact(rule.Summary),
        redactor.Redact(rule.Rationale),
        rule.Check.Language,
        [.. rule.Check.Files.Select(redactor.Redact)],
        redactor.Redact(rule.Check.Rule.GetRawText()),
        rule.Fix is { } fix ? redactor.Redact(fix) : null,
        redactor.Redact(rule.Message),
        [.. rule.Invalid.Select(redactor.Redact)],
        [.. rule.Valid.Select(redactor.Redact)]);

    public IReadOnlyList<RuleExample> Invalid =>
        [.. InvalidCases.Select((code, index) => new RuleExample($"invalid case {index + 1}", code.Value, MustHit: true, Shown: true))];

    public IReadOnlyList<RuleExample> Valid =>
        [.. ValidCases.Select((code, index) => new RuleExample($"valid case {index + 1}", code.Value, MustHit: false, Shown: true))];

    public IReadOnlyList<NewCandidateExample> Examples =>
    [
        .. InvalidCases.Select(code => new NewCandidateExample(CandidateExampleKind.Invalid, code, CandidateExampleSource.Pack)),
        .. ValidCases.Select(code => new NewCandidateExample(CandidateExampleKind.Valid, code, CandidateExampleSource.Pack)),
    ];

    /// <summary>The rule fields for <see cref="Core.Checks.ICandidateRuleParser"/>, the rule object as its JSON text.</summary>
    public CandidateRuleText Candidate(string? fix) => new(
        Id, Summary.Value, Rationale.Value, Language, [.. Files.Select(file => file.Value)], CheckBody.Value, Message.Value, fix);

    /// <summary>The rule part of the candidate stored as <paramref name="ruleId"/>, with the fix or the reason it was dropped.</summary>
    public NewCandidateRule Rule(string ruleId, Redacted<string>? fixRejectedReason) => new(
        ruleId,
        Summary,
        Rationale,
        Language,
        Files,
        CheckBody,
        fixRejectedReason is null ? Fix : null,
        fixRejectedReason,
        Message);
}
