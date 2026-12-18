using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Agent.Generation;

/// <summary>
/// The attempts of SPEC.md §7.5 steps 2 and 3 and §7.19 step 2, shared by the learned and the words generator (DECISIONS
/// P3-5, P3-11 f, P3-12): each attempt asks C4 for the check, and optionally a fix, and runs the validation ladder and,
/// for a fix, the fix validation, sending Tenet's own reason for the last failure back, at most
/// <c>learning.max_generation_attempts</c> times. The stored check body is the rule object's JSON text; an attempt fails
/// when redacting it would change it, so the stored rule is the validated one (DECISIONS P3-4 g). A rule that passes with
/// a valid fix, or with none offered, ends the attempts. A rule that passes while its fix fails is kept as the fallback
/// and the fix is retried; after the last attempt the latest such rule is returned without its fix, with the reason
/// recorded (§7.19 step 2). With no fix validation, a fix C4 offers is not stored.
/// </summary>
internal static class CheckAttempts
{
    private const string InvalidOutput =
        "Invalid output: the answer was not a valid C4 record (a JSON object with a non-empty RuleObject of at most 12,000 characters and a Fix that is null or at most 2,000 characters).";

    private const string ChangedByRedaction =
        "The rule changes under secret redaction, so it cannot be stored as validated; do not write anything that looks like a secret into the rule.";

    private const string FixRefused = "The rule passed every check, but its fix was refused: ";

    /// <summary>
    /// The fix validation of SPEC.md §7.19 step 2 for a rule that passed the ladder: null when the fix passes, otherwise
    /// the reason it was refused.
    /// </summary>
    public delegate Task<Result<string?>> FixCheck(CandidateRuleText candidate, RuleCheck check, string fix, CancellationToken cancellationToken);

    /// <summary>
    /// The generated rule (with <c>FixRejectedReason</c> set when it is kept without its fix), or none with the last
    /// attempt's reason. Stops with a failure that is not the rule's (budget, request, database, check engine other than
    /// RuleInvalid, the fix applier, the conflict check).
    /// </summary>
    public static async Task<Result<(GeneratedRule? Rule, string Reason)>> RunAsync(
        LlmCallRunner runner,
        RuleValidationLadder ladder,
        IRedactor redactor,
        int maxAttempts,
        IReadOnlyList<PromptSection> stable,
        StoredFields fields,
        IReadOnlyList<RuleExample> examples,
        FixCheck? fixCheck,
        CancellationToken cancellationToken)
    {
        var reason = string.Empty;
        GeneratedRule? withoutFix = null;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var input = new LlmInput(stable, attempt == 1 ? [] : [RuleGenerationInput.Failure(attempt - 1, reason, redactor)]);
            var tried = await AttemptAsync(runner, ladder, redactor, attempt, input, fields, examples, fixCheck, cancellationToken)
                .ConfigureAwait(false);
            if (!tried.IsSuccess)
            {
                return Result<(GeneratedRule?, string)>.Failure(tried.Error);
            }

            if (tried.Value.Rule is { } rule && tried.Value.Reason is null)
            {
                return Result<(GeneratedRule?, string)>.Success((rule, string.Empty));
            }

            // SPEC.md §7.19 step 2: a rule that passed keeps its place while its fix is retried.
            withoutFix = tried.Value.Rule ?? withoutFix;
            reason = tried.Value.Rule is null ? tried.Value.Reason! : FixRefused + tried.Value.Reason;
        }

        return Result<(GeneratedRule?, string)>.Success((withoutFix, reason));
    }

    // One attempt: C4, the validation ladder, the check body as it is stored (DECISIONS P3-4 g), then the fix if there is
    // one and it is validated. The outcome is a rule with no reason (done), a rule with the reason its fix was refused
    // (kept without the fix), or no rule and the reason the attempt failed.
    private static async Task<Result<(GeneratedRule? Rule, string? Reason)>> AttemptAsync(
        LlmCallRunner runner,
        RuleValidationLadder ladder,
        IRedactor redactor,
        int attempt,
        LlmInput input,
        StoredFields fields,
        IReadOnlyList<RuleExample> examples,
        FixCheck? fixCheck,
        CancellationToken cancellationToken)
    {
        var written = await runner.RunAsync(C4Call.ForAttempt(attempt), input, cancellationToken).ConfigureAwait(false);
        if (!written.IsSuccess)
        {
            return written.Error.Code == ErrorCode.LlmRefused
                ? Result<(GeneratedRule?, string?)>.Success((null, InvalidOutput))
                : Result<(GeneratedRule?, string?)>.Failure(written.Error);
        }

        var ruleYaml = redactor.Redact(written.Value.RuleObject).Value;
        var validated = await ladder.RunAsync(fields.Candidate(ruleYaml), examples, cancellationToken).ConfigureAwait(false);
        if (!validated.IsSuccess)
        {
            return Result<(GeneratedRule?, string?)>.Failure(validated.Error);
        }

        if (validated.Value.Check is not { } check)
        {
            return Result<(GeneratedRule?, string?)>.Success((null, validated.Value.Reason));
        }

        var json = check.Rule.GetRawText();
        var body = redactor.Redact(json);
        if (body.Value != json)
        {
            return Result<(GeneratedRule?, string?)>.Success((null, ChangedByRedaction));
        }

        if (fixCheck is null || written.Value.Fix is not { } fix)
        {
            return Result<(GeneratedRule?, string?)>.Success((new GeneratedRule(fields.Rule(body, null, null), check), null));
        }

        var fixReason = await fixCheck(fields.Candidate(ruleYaml, fix), check, fix, cancellationToken).ConfigureAwait(false);
        if (!fixReason.IsSuccess)
        {
            return Result<(GeneratedRule?, string?)>.Failure(fixReason.Error);
        }

        return fixReason.Value is { } refused
            ? Result<(GeneratedRule?, string?)>.Success((new GeneratedRule(fields.Rule(body, null, redactor.Redact(refused)), check), refused))
            : Result<(GeneratedRule?, string?)>.Success((new GeneratedRule(fields.Rule(body, redactor.Redact(fix), null), check), null));
    }
}
