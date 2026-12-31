using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Agent.Generation;

/// <summary>
/// Generates the check of a rule stated in words (SPEC.md §7.5, §7.17 step 4, §9; FR-22; DECISIONS P3-11 e, f, o): the
/// words variant of C3 names the rule from the statement and the confirmed examples, then the attempts of the learned
/// generator (C4 and the validation ladder, at most <c>learning.max_generation_attempts</c>) write and check it on every
/// confirmed example. A fix C4 offers is validated as SPEC.md §7.19 step 2 says for a rule from words: the fixed code of
/// each invalid example must equal a valid example of the candidate (DECISIONS W4-e). No rule is a result with Tenet's
/// reason; it stores nothing and never approves a rule (AGENTS.md rule 12).
/// </summary>
public sealed class LlmWordsRuleGenerator : IWordsRuleGenerator
{
    private const string C3Refused = "the model's C3 output failed validation three times";

    private const string FixChangedByRedaction =
        "The fix changes under secret redaction, so it cannot be stored as validated; do not write anything that looks like a secret into the fix.";

    private readonly LlmCallRunner runner;
    private readonly RuleValidationLadder ladder;
    private readonly FixValidator fixValidator;
    private readonly ICandidateRuleParser parser;
    private readonly IRedactor redactor;
    private readonly int maxGenerationAttempts;

    /// <summary>Creates the generator; <paramref name="maxGenerationAttempts"/> is the repo config's <c>learning.max_generation_attempts</c>.</summary>
    public LlmWordsRuleGenerator(
        LlmCallRunner runner,
        RuleValidationLadder ladder,
        FixValidator fixValidator,
        ICandidateRuleParser parser,
        IRedactor redactor,
        int maxGenerationAttempts)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(fixValidator);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGenerationAttempts, 1);
        this.runner = runner;
        this.ladder = ladder;
        this.fixValidator = fixValidator;
        this.parser = parser;
        this.redactor = redactor;
        this.maxGenerationAttempts = maxGenerationAttempts;
    }

    /// <inheritdoc />
    public async Task<Result<WordsRuleGeneration>> GenerateAsync(
        Redacted<string> statement, WordsExamples confirmed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(confirmed);
        var sections = WordsGenerationInput.Sections(statement, confirmed, redactor);
        var inferred = await runner.RunAsync(
            C3Call.ForWords(confirmed.Language, confirmed.Files, parser, redactor), new LlmInput(sections, []), cancellationToken)
            .ConfigureAwait(false);
        if (!inferred.IsSuccess)
        {
            return inferred.Error.Code == ErrorCode.LlmRefused
                ? Result<WordsRuleGeneration>.Success(new WordsRuleGeneration(null, C3Refused))
                : Result<WordsRuleGeneration>.Failure(inferred.Error);
        }

        var fields = StoredFields.OfWords(inferred.Value, confirmed.Language, confirmed.Files, redactor);
        IReadOnlyList<PromptSection> stable = [.. sections, .. RuleGenerationInput.Inferred(fields, redactor)];
        var examples = WordsGenerationInput.Examples(confirmed);
        var written = await CheckAttempts.RunAsync(
            runner,
            ladder,
            redactor,
            maxGenerationAttempts,
            stable,
            fields,
            examples,
            (candidate, check, fix, token) => FixReasonAsync(candidate, check, fix, examples, token),
            cancellationToken)
            .ConfigureAwait(false);
        if (!written.IsSuccess)
        {
            return Result<WordsRuleGeneration>.Failure(written.Error);
        }

        return Result<WordsRuleGeneration>.Success(written.Value.Rule is { } rule
            ? new WordsRuleGeneration(rule, null)
            : new WordsRuleGeneration(null, written.Value.Reason));
    }

    // SPEC.md §7.19 step 2: the stored fix is the validated one, so a fix that redaction would change is refused; the
    // fixed invalid examples are compared with the valid ones (DECISIONS W4-e).
    private async Task<Result<string?>> FixReasonAsync(
        CandidateRuleText candidate, RuleCheck check, string fix, IReadOnlyList<RuleExample> examples, CancellationToken cancellationToken) =>
        redactor.Redact(fix).Value != fix
            ? Result<string?>.Success(FixChangedByRedaction)
            : await fixValidator.ValidateWithValidCasesAsync(
                candidate,
                check,
                [.. examples.Where(example => example.MustHit)],
                [.. examples.Where(example => !example.MustHit)],
                cancellationToken).ConfigureAwait(false);
}
