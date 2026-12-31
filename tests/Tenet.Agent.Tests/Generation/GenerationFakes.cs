using System.Buffers;
using System.Text.Json;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Generation;

// A stand-in for CandidateRuleParser (tested in Tenet.Checks.Tests): the id must be a rule id, the text fields and
// globs not empty, and the rule object `pattern: <text>`.
internal sealed class FakeCandidateRuleParser : ICandidateRuleParser
{
    private const string Prefix = "pattern: ";

    public Result<RuleCheck> Parse(CandidateRuleText candidate)
    {
        if (!RuleId.IsValid(candidate.RuleId) || candidate.Summary.Length == 0 || candidate.Message.Length == 0 || candidate.Files.Count == 0)
        {
            return Result<RuleCheck>.Failure(new Error(ErrorCode.RuleInvalid, "the generated rule: a field breaks SPEC.md §5.3."));
        }

        if (candidate.Fix is { Length: 0 or > 2000 })
        {
            return Result<RuleCheck>.Failure(new Error(ErrorCode.RuleInvalid, "the generated rule: 'fix' must be 1 to 2000 characters."));
        }

        if (!candidate.RuleYaml.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return Result<RuleCheck>.Failure(new Error(ErrorCode.RuleInvalid, "the generated rule: the rule object must be a mapping."));
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("pattern", candidate.RuleYaml[Prefix.Length..]);
            writer.WriteEndObject();
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return Result<RuleCheck>.Success(new RuleCheck(candidate.RuleId, candidate.Language, candidate.Files, document.RootElement.Clone()));
    }
}

// Hits a snippet when it contains the rule's pattern text; refuses the pattern "rejected" as ast-grep would.
internal sealed class FakeCheckEngine : ICheckEngine
{
    public const string Message = "ENGINE-OWN-TEXT: Cannot parse rule.";

    public string Name => "ast-grep";

    public Error? RunFailure { get; set; }

    public List<string> Snippets { get; } = [];

    public List<int> RuleCounts { get; } = [];

    public int Validated { get; private set; }

    public Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken)
    {
        Validated++;
        return Task.FromResult(Pattern(rule) == "rejected"
            ? Result.Failure(new Error(ErrorCode.RuleInvalid, Message))
            : Result.Success());
    }

    public Task<Result<IReadOnlyList<Hit>>> RunAsync(
        IReadOnlyList<RuleCheck> rules, string repoRoot, IReadOnlyList<string> repoRelativeFiles, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Generation runs rules on snippets only.");

    public Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken)
    {
        if (RunFailure is { } failure)
        {
            return Task.FromResult(Result<IReadOnlyList<Hit>>.Failure(failure));
        }

        // The fix validation's parse check: a rule of kind ERROR, which hits code holding "SYNTAX-ERROR".
        if (rules[0].Rule.TryGetProperty("kind", out var kind))
        {
            ParseChecks++;
            (ParseLanguage, ParseKind) = (rules[0].Language, kind.GetString());
            IReadOnlyList<Hit> errors = snippet.Contains("SYNTAX-ERROR", StringComparison.Ordinal) ? [new Hit(rules[0].RuleId, "", 1)] : [];
            return Task.FromResult(Result<IReadOnlyList<Hit>>.Success(errors));
        }

        Snippets.Add(snippet);
        RuleCounts.Add(rules.Count);
        IReadOnlyList<Hit> hits = snippet.Contains(Pattern(rules[0]), StringComparison.Ordinal) ? [new Hit(rules[0].RuleId, "", 1)] : [];
        return Task.FromResult(Result<IReadOnlyList<Hit>>.Success(hits));
    }

    public int ParseChecks { get; private set; }

    public string? ParseLanguage { get; private set; }

    public string? ParseKind { get; private set; }

    private static string Pattern(RuleCheck rule) => rule.Rule.GetProperty("pattern").GetString()!;
}


// Replaces the rule's pattern text with the fix text, as ast-grep would with a fix template and no meta variables.
internal sealed class FakeFixApplier : IFixApplier
{
    public Error? Failure { get; set; }

    public List<string> Snippets { get; } = [];

    public List<string> Fixes { get; } = [];

    public Task<Result<string>> ApplyToSnippetAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken)
    {
        Snippets.Add(snippet);
        Fixes.Add(fix);
        return Task.FromResult(Failure is { } failure
            ? Result<string>.Failure(failure)
            : Result<string>.Success(snippet.Replace(rule.Rule.GetProperty("pattern").GetString()!, fix, StringComparison.Ordinal)));
    }

    // Rule generation applies fixes to whole snippets only.
    public Task<Result<IReadOnlyList<FixReplacement>>> FindReplacementsAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

// An approved rule that hits any code containing "APPROVED".
internal sealed class FakeConflictChecker : IRuleConflictChecker
{
    public const string ApprovedRuleId = "approved-secret-rule";

    public Error? Failure { get; set; }

    public string? Language { get; private set; }

    public List<string> Examples { get; } = [];

    public Task<Result<IReadOnlyList<RuleConflict>>> FindAsync(
        string language, IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> validExamples, CancellationToken cancellationToken)
    {
        Language = language;
        Examples.AddRange(validExamples.Select(example => example.Value));
        if (Failure is { } failure)
        {
            return Task.FromResult(Result<IReadOnlyList<RuleConflict>>.Failure(failure));
        }

        IReadOnlyList<RuleConflict> found =
        [
            .. validExamples.Select((example, index) => (example, index))
                .Where(pair => pair.example.Value.Contains("APPROVED", StringComparison.Ordinal))
                .Select(pair => new RuleConflict(ApprovedRuleId, pair.index, 1)),
        ];
        return Task.FromResult(Result<IReadOnlyList<RuleConflict>>.Success(found));
    }
}
