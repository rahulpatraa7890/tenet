using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Generation;

/// <summary>
/// Writes the examples of a rule stated in words with call C6 (SPEC.md §7.17 step 2, §9; DECISIONS P3-11 d, o): the
/// request holds the statement and the developer's examples, each in its own data section (R-SEC-8), all redacted
/// (R-SEC-1); the developer's examples are kept as they are and come first within each kind; the model's are redacted
/// before they are returned.
/// </summary>
public sealed class LlmRuleExampleWriter : IRuleExampleWriter
{
    private readonly LlmCallRunner runner;
    private readonly ICandidateRuleParser parser;
    private readonly IRedactor redactor;
    private readonly int maxCorrectionLines;

    /// <summary>Creates the writer; <paramref name="maxCorrectionLines"/> is the repo config's <c>learning.max_correction_lines</c>.</summary>
    public LlmRuleExampleWriter(LlmCallRunner runner, ICandidateRuleParser parser, IRedactor redactor, int maxCorrectionLines)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCorrectionLines, 1);
        this.runner = runner;
        this.parser = parser;
        this.redactor = redactor;
        this.maxCorrectionLines = maxCorrectionLines;
    }

    /// <inheritdoc />
    public async Task<Result<WordsExamples>> WriteAsync(WordsRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sections = new List<PromptSection> { new("statement", request.Statement) };
        if (request.Bad is { } bad)
        {
            sections.Add(new("developer_invalid", bad));
        }

        if (request.Good is { } good)
        {
            sections.Add(new("developer_valid", good));
        }

        var call = C6Call.For(request.Bad is null ? 0 : 1, request.Good is null ? 0 : 1, maxCorrectionLines, parser, redactor);
        var written = await runner.RunAsync(call, new LlmInput([], sections), cancellationToken).ConfigureAwait(false);
        if (!written.IsSuccess)
        {
            return Result<WordsExamples>.Failure(written.Error);
        }

        var output = written.Value;
        var examples = new List<NewCandidateExample>();
        Add(CandidateExampleKind.Invalid, request.Bad, output.Invalid);
        Add(CandidateExampleKind.Valid, request.Good, output.Valid);
        return Result<WordsExamples>.Success(new WordsExamples(
            output.Language, [.. output.FilesGlobs.Select(redactor.Redact)], examples));

        void Add(CandidateExampleKind kind, Redacted<string>? developer, IReadOnlyList<string> fromModel)
        {
            if (developer is not null)
            {
                examples.Add(new NewCandidateExample(kind, developer, CandidateExampleSource.Developer));
            }

            examples.AddRange(fromModel.Select(code => new NewCandidateExample(kind, redactor.Redact(code), CandidateExampleSource.Llm)));
        }
    }
}
