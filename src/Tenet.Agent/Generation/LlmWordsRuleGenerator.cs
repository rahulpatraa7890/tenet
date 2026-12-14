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
/// confirmed example. No rule is a result with Tenet's reason; it stores nothing and never approves a rule (AGENTS.md
/// rule 12).
/// </summary>
public sealed class LlmWordsRuleGenerator : IWordsRuleGenerator
{
    private const string C3Refused = "the model's C3 output failed validation three times";

    private readonly LlmCallRunner runner;
    private readonly RuleValidationLadder ladder;
    private readonly ICandidateRuleParser parser;
    private readonly IRedactor redactor;
    private readonly int maxGenerationAttempts;

    /// <summary>Creates the generator; <paramref name="maxGenerationAttempts"/> is the repo config's <c>learning.max_generation_attempts</c>.</summary>
    public LlmWordsRuleGenerator(
        LlmCallRunner runner, RuleValidationLadder ladder, ICandidateRuleParser parser, IRedactor redactor, int maxGenerationAttempts)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGenerationAttempts, 1);
        this.runner = runner;
        this.ladder = ladder;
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
        var written = await CheckAttempts.RunAsync(
            runner, ladder, redactor, maxGenerationAttempts, stable, fields, WordsGenerationInput.Examples(confirmed), fixCheck: null, cancellationToken)
            .ConfigureAwait(false);
        if (!written.IsSuccess)
        {
            return Result<WordsRuleGeneration>.Failure(written.Error);
        }

        return Result<WordsRuleGeneration>.Success(written.Value.Rule is { } rule
            ? new WordsRuleGeneration(rule, null)
            : new WordsRuleGeneration(null, written.Value.Reason));
    }
}
