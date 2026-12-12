using Tenet.Agent.Llm;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Agent.Generation;

/// <summary>
/// The attempts of SPEC.md §7.5 steps 2 and 3, shared by the learned and the words generator (DECISIONS P3-5, P3-11 f):
/// each attempt asks C4 for the check and runs the validation ladder, sending Tenet's own reason for the last failure
/// back, at most <c>learning.max_generation_attempts</c> times. The stored check body is the rule object's JSON text;
/// an attempt fails when redacting it would change it, so the stored rule is the validated one (DECISIONS P3-4 g).
/// </summary>
internal static class CheckAttempts
{
    private const string InvalidOutput = "Invalid output: the answer was not a valid C4 record (a JSON object with a non-empty RuleObject of at most 12,000 characters).";

    private const string ChangedByRedaction =
        "The rule changes under secret redaction, so it cannot be stored as validated; do not write anything that looks like a secret into the rule.";

    /// <summary>
    /// The generated rule, or none with the last attempt's reason. Stops with a failure that is not the rule's (budget,
    /// request, database, check engine other than RuleInvalid).
    /// </summary>
    public static async Task<Result<(GeneratedRule? Rule, string Reason)>> RunAsync(
        LlmCallRunner runner,
        RuleValidationLadder ladder,
        IRedactor redactor,
        int maxAttempts,
        IReadOnlyList<PromptSection> stable,
        StoredFields fields,
        IReadOnlyList<RuleExample> examples,
        CancellationToken cancellationToken)
    {
        var reason = string.Empty;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var input = new LlmInput(stable, attempt == 1 ? [] : [RuleGenerationInput.Failure(attempt - 1, reason, redactor)]);
            var tried = await AttemptAsync(runner, ladder, redactor, attempt, input, fields, examples, cancellationToken).ConfigureAwait(false);
            if (!tried.IsSuccess)
            {
                return Result<(GeneratedRule?, string)>.Failure(tried.Error);
            }

            if (tried.Value.Rule is { } rule)
            {
                return Result<(GeneratedRule?, string)>.Success((rule, string.Empty));
            }

            reason = tried.Value.Reason!;
        }

        return Result<(GeneratedRule?, string)>.Success((null, reason));
    }

    // One attempt: C4, then the validation ladder, then the check body as it is stored (DECISIONS P3-4 g).
    private static async Task<Result<(GeneratedRule? Rule, string? Reason)>> AttemptAsync(
        LlmCallRunner runner,
        RuleValidationLadder ladder,
        IRedactor redactor,
        int attempt,
        LlmInput input,
        StoredFields fields,
        IReadOnlyList<RuleExample> examples,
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
        return body.Value == json
            ? Result<(GeneratedRule?, string?)>.Success((new GeneratedRule(fields.Rule(body), check), null))
            : Result<(GeneratedRule?, string?)>.Success((null, ChangedByRedaction));
    }
}
