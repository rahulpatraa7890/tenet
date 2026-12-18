using System.Text.Json;
using Tenet.Agent.Generation;
using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Generation;

// SPEC.md §7.19 steps 1 and 2 and FR-24 (generation): C4 may return a fix with the rule. It is validated after the four
// steps of §7.5 on every correction's before: the result must equal that correction's after (whitespace normalised),
// parse, no longer be hit by the rule and not be hit by any approved rule. A failed fix is retried within the attempts;
// after that the rule is kept without it and the reason is recorded. Fakes as in LlmRuleGeneratorTests: the fake fix
// applier replaces the rule's pattern text with the fix text.
public sealed partial class LlmRuleGeneratorTests
{
    [Fact]
    public async Task FR24_AFixThatGivesEveryCorrectionsAfterText_IsKeptWithTheRule()
    {
        await ProposedClusterAsync(
            Silent(S1, before: "db.query(1);", after: "orders.list(1);"), Silent(S2, before: "x = db.query(2);", after: "x = orders.list(2);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.list"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        var rule = generated.Value.Rule!;
        Assert.Equal("orders.list", rule.Candidate.Fix!.Value);
        Assert.Null(rule.Candidate.FixRejectedReason);
        Assert.Equal(["db.query(1);", "x = db.query(2);"], fixes.Snippets);
        Assert.All(fixes.Fixes, fix => Assert.Equal("orders.list", fix));
        Assert.Contains("orders.list(1);", engine.Snippets);
        Assert.Contains("x = orders.list(2);", engine.Snippets);
        Assert.Equal(2, engine.ParseChecks);
        Assert.Equal("typescript", conflicts.Language);
        Assert.Equal(["orders.list(1);", "x = orders.list(2);"], conflicts.Examples);
        Assert.Equal(2, llm.Requests.Count);
    }

    // SPEC.md §7.19 step 2: the comparison normalises whitespace (runs of whitespace are one space; ends are trimmed).
    [Fact]
    public async Task FR24_TheAfterText_IsComparedWithWhitespaceNormalised()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);\n\n", after: "  orders.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.list"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal("orders.list", generated.Value.Rule!.Candidate.Fix!.Value);
    }

    // FR-24 acceptance: a fix that does not give the correction's after text, or deletes the code, is rejected; after the
    // last attempt the rule is kept without it and the reason is recorded. The cluster is not closed.
    [Theory]
    [InlineData("orders.find", "The fix does not turn before_1 into after_1.")]
    [InlineData(" ", "The fix does not turn before_1 into after_1.")]
    [InlineData("", "The fix is not valid check.fix text")]
    public async Task FR24_AFixThatDoesNotGiveTheAfterText_OrDeletesTheCode_IsRejected_AndTheRuleKeptWithoutIt(string fix, string reason)
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", fix)).Reply(C4Fix("db.query", fix));

        var generated = await Generator(maxAttempts: 2).GenerateAsync(cluster, Token);

        var rule = generated.Value.Rule!;
        Assert.Null(rule.Candidate.Fix);
        Assert.StartsWith(reason, rule.Candidate.FixRejectedReason!.Value, StringComparison.Ordinal);
        Assert.Equal("""{"pattern":"db.query"}""", rule.Candidate.CheckBody.Value);
        Assert.Equal(3, llm.Requests.Count);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // SPEC.md §7.19 step 2: a failed fix is retried within learning.max_generation_attempts, with Tenet's own reason.
    [Fact]
    public async Task FR24_AFailedFix_IsRetried_WithTenetsReason_AndALaterGoodFix_IsKept()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.find")).Reply(C4Fix("db.query", "orders.list"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal("orders.list", generated.Value.Rule!.Candidate.Fix!.Value);
        Assert.Null(generated.Value.Rule.Candidate.FixRejectedReason);
        var (messages, options) = llm.Requests[2];
        Assert.Equal(
            "Attempt 1 failed: The rule passed every check, but its fix was refused: The fix does not turn before_1 into after_1.",
            Section(messages[1].Text!, "failure"));
        AssertOptions(options, 2048, Microsoft.Extensions.AI.ReasoningEffort.High);
    }

    // The rule that passed is kept although a later attempt's rule fails the ladder: the fix's retries never lose it.
    [Fact]
    public async Task FR24_WhenLaterAttemptsFailTheLadder_TheLastRuleThatPassed_IsKeptWithoutItsFix()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.find")).Reply(C4Answer("nothing.matches")).Reply(C4Answer("nothing.either"));

        var generated = await Generator(maxAttempts: 3).GenerateAsync(cluster, Token);

        var rule = generated.Value.Rule!;
        Assert.Equal("""{"pattern":"db.query"}""", rule.Candidate.CheckBody.Value);
        Assert.Null(rule.Candidate.Fix);
        Assert.Equal("The fix does not turn before_1 into after_1.", rule.Candidate.FixRejectedReason!.Value);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // A later attempt whose rule passes with no fix wins: the rule is kept without a fix and nothing was rejected for it.
    [Fact]
    public async Task FR24_ALaterRuleWithNoFix_IsKept_WithNoRejectedReason()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.find")).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal((null, null), (generated.Value.Rule!.Candidate.Fix, generated.Value.Rule.Candidate.FixRejectedReason));
    }

    // FR-24 acceptance: a fix that leaves a hit is rejected. Here the fixed code equals the after text once whitespace is
    // normalised, but the rule still hits it.
    [Fact]
    public async Task FR24_AFixThatLeavesAHit_IsRejected()
    {
        await ProposedClusterAsync(Silent(S1, before: "x y;", after: "x\ny;"));
        llm.Reply(C3Answer()).Reply(C4Fix("x y", "x y"));

        var generated = await Generator(maxAttempts: 1).GenerateAsync(cluster, Token);

        Assert.Equal("The rule still matches before_1 after the fix.", generated.Value.Rule!.Candidate.FixRejectedReason!.Value);
        Assert.Null(generated.Value.Rule.Candidate.Fix);
    }

    // SPEC.md §7.19 step 2: the fixed code must parse with no error nodes (an ast-grep `kind: ERROR` rule in the
    // candidate's language).
    [Fact]
    public async Task FR24_AFixWhoseResultDoesNotParse_IsRejected()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "SYNTAX-ERROR(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "SYNTAX-ERROR"));

        var generated = await Generator(maxAttempts: 1).GenerateAsync(cluster, Token);

        Assert.Equal("The fix turns before_1 into code that does not parse.", generated.Value.Rule!.Candidate.FixRejectedReason!.Value);
        Assert.Equal(1, engine.ParseChecks);
        Assert.Equal(("typescript", "ERROR"), (engine.ParseLanguage, engine.ParseKind));
    }

    // SPEC.md §7.19 step 2 and §7.7: the fixed code must not be hit by any approved rule; the reason names no rule.
    [Fact]
    public async Task FR24_AFixWhoseResultAnApprovedRuleHits_IsRejected_WithoutNamingThatRule()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "APPROVED.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "APPROVED.list")).Reply(C4Fix("db.query", "APPROVED.list"));

        var generated = await Generator(maxAttempts: 2).GenerateAsync(cluster, Token);

        Assert.Equal("An approved rule matches before_1 after the fix.", generated.Value.Rule!.Candidate.FixRejectedReason!.Value);
        Assert.DoesNotContain(FakeConflictChecker.ApprovedRuleId, Section(llm.Requests[2].Messages[1].Text!, "failure"), StringComparison.Ordinal);
    }

    // The before of a correction with no after cannot be checked against its after, so the fix is rejected.
    [Fact]
    public async Task FR24_ACorrectionWithNoAfter_RejectsTheFix()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"), Chat(S2, Statement, before: "db.query(2);", after: null));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.list"));

        var generated = await Generator(maxAttempts: 1).GenerateAsync(cluster, Token);

        Assert.Equal(
            "The fix cannot be checked against before_2: its correction has no after code.",
            generated.Value.Rule!.Candidate.FixRejectedReason!.Value);
    }

    // DECISIONS P3-5: an example the model did not see is never named; a fix that fails on one says so in general words.
    [Fact]
    public async Task FR24_AFixThatFailsOnAnExampleNotShown_DoesNotNameIt()
    {
        var many = Enumerable.Range(1, 10).Select(i => Silent(S1, before: "db.query(" + i + ");", after: "orders.list(" + i + ");")).ToList();
        many.Add(Silent(S2, before: "db.query(11);", after: "other.thing(11);"));
        await ProposedClusterAsync([.. many]);
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.list"));

        var generated = await Generator(maxAttempts: 1).GenerateAsync(cluster, Token);

        Assert.Equal(
            "The fix does not turn an example not shown to you into its corrected code.",
            generated.Value.Rule!.Candidate.FixRejectedReason!.Value);
    }

    // DECISIONS P3-12 (d): the fix validation checks the examples the model saw first, whatever order it is given them in,
    // so a refusal names a shown example when one fails.
    [Fact]
    public async Task FR24_TheFixValidation_ChecksTheShownExamplesFirst()
    {
        var parser = new FakeCandidateRuleParser();
        var candidate = new CandidateRuleText("no-db", "s", "r", "typescript", ["**/*.ts"], "pattern: db.query", "m", "orders.find");
        var check = parser.Parse(candidate).Value;
        FixExample Example(int index, bool shown) => new(
            new RuleExample("before_" + index, "db.query(" + index + ");", MustHit: true, shown),
            new RuleExample("after_" + index, "orders.list(" + index + ");", MustHit: false, shown));

        var reason = await new FixValidator(parser, fixes, engine, conflicts, database.Redactor)
            .ValidateAsync(candidate, check, [Example(11, shown: false), Example(1, shown: true)], Token);

        Assert.Equal("The fix does not turn before_1 into after_1.", reason.Value);
        Assert.Equal(["db.query(1);"], fixes.Snippets);
    }

    // SPEC.md §7.19 step 2: a fixed result over the engine's 1 MiB snippet limit is refused before it reaches the engine.
    // Each "x" becomes "y" and 1,999 spaces, which equals the after text once whitespace is normalised.
    [Fact]
    public async Task FR24_AFixThatMakesTheCodeTooLargeToCheck_IsRejected()
    {
        const int Hits = 600;
        await ProposedClusterAsync(Silent(
            S1, before: string.Join(' ', Enumerable.Repeat("x", Hits)), after: string.Join(' ', Enumerable.Repeat("y", Hits))));
        llm.Reply(C3Answer()).Reply(C4Fix("x", "y" + new string(' ', 1_999)));

        var generated = await Generator(maxAttempts: 1).GenerateAsync(cluster, Token);

        Assert.Equal("The fix makes before_1 too large to check.", generated.Value.Rule!.Candidate.FixRejectedReason!.Value);
        Assert.All(engine.Snippets, snippet => Assert.True(snippet.Length <= Tenet.Core.Checks.ICheckEngine.MaxSnippetBytes));
        Assert.Equal(0, engine.ParseChecks);
    }

    // DECISIONS P3-5 (review): the engine's own message never goes back to the model; a fix it rejects is a fixed sentence.
    [Fact]
    public async Task FR24_AFixTheEngineRejects_GoesBackAsAFixedSentence_NeverTheEnginesMessage()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        fixes.Failure = new Error(ErrorCode.RuleInvalid, FakeCheckEngine.Message);
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "$B")).Reply(C4Fix("db.query", "$B"));

        var generated = await Generator(maxAttempts: 2).GenerateAsync(cluster, Token);

        Assert.Equal("ast-grep did not accept the fix.", generated.Value.Rule!.Candidate.FixRejectedReason!.Value);
        Assert.All(llm.Requests, request => Assert.DoesNotContain("ENGINE-OWN-TEXT", request.Messages[1].Text!, StringComparison.Ordinal));
    }

    // DECISIONS P3-5 (g): any other failure while checking the fix stops generation, and the cluster stays proposed.
    [Fact]
    public async Task FR24_AnEngineFailureWhileCheckingTheFix_StopsGeneration_AndTheClusterStaysProposed()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        fixes.Failure = new Error(ErrorCode.Timeout, "ast-grep timed out");
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.list"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.Timeout, generated.Error.Code);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // DECISIONS P3-8 (e): a failing conflict check (rules folder or engine) is fail closed: generation stops.
    [Fact]
    public async Task FR24_AFailingConflictCheck_StopsGeneration()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        conflicts.Failure = new Error(ErrorCode.CheckEngineFailed, "rules folder");
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "orders.list"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, generated.Error.Code);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // R-SEC-1: the reply is redacted before it is read, so a secret in a fix is never stored, applied or sent back.
    [Fact]
    public async Task FR24_ASecretInAFix_IsNeverStored_AppliedOrSentBack()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", Key)).Reply(C4Fix("db.query", Key));

        var generated = await Generator(maxAttempts: 2).GenerateAsync(cluster, Token);

        Assert.Null(generated.Value.Rule!.Candidate.Fix);
        Assert.NotNull(generated.Value.Rule.Candidate.FixRejectedReason);
        Assert.All(fixes.Fixes, fix => Assert.DoesNotContain(Key, fix, StringComparison.Ordinal));
        Assert.All(llm.Requests, request => Assert.DoesNotContain(Key, request.Messages[1].Text!, StringComparison.Ordinal));
    }

    // DECISIONS P3-4 (g): a fix that would change when redacted on its own is not stored as validated, and is not applied.
    [Fact]
    public async Task FR24_AFixThatChangesUnderRedaction_IsRejected()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list(1);"));
        llm.Reply(C3Answer()).Reply(C4Fix("db.query", "ZZ"));

        var generated = await Generator(maxAttempts: 1, redactor: new WholeTextRedactor(database.Redactor, "ZZ")).GenerateAsync(cluster, Token);

        Assert.Null(generated.Value.Rule!.Candidate.Fix);
        Assert.Contains("redaction", generated.Value.Rule.Candidate.FixRejectedReason!.Value, StringComparison.Ordinal);
        Assert.Empty(fixes.Snippets);
    }

    // SPEC.md §7.19 step 1, R-LLM-2: a fix over 2,000 characters is invalid output, retried twice, then a failed attempt.
    [Fact]
    public async Task FR24_AFixOver2000Characters_IsInvalidOutput()
    {
        await ProposedClusterAsync(Silent(S1));
        var tooLong = C4Fix("db.query", new string('a', 2001));
        llm.Reply(C3Answer()).Reply(tooLong).Reply(tooLong).Reply(tooLong).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.NotNull(generated.Value.Rule);
        Assert.StartsWith("Attempt 1 failed: Invalid output", Section(llm.Requests[4].Messages[1].Text!, "failure"), StringComparison.Ordinal);
    }

    // SPEC.md §9 (C4 row): the prompt asks for the optional Fix beside the rule object.
    [Fact]
    public void FR24_TheC4Prompt_AsksForTheOptionalFix()
    {
        var prompt = PromptLoader.ForTenet().Load("C4").Text;

        Assert.Contains("{\"RuleObject\": string, \"Fix\": string or null}", prompt, StringComparison.Ordinal);
    }

    private static string C4Fix(string pattern, string fix) =>
        "{\"RuleObject\":\"pattern: " + pattern + "\",\"Fix\":\"" + JsonEncodedText.Encode(fix) + "\"}";

    // The real redactor, which also treats one whole text as a secret: a fix that passes redaction inside the reply but not
    // on its own.
    private sealed class WholeTextRedactor(Tenet.Core.Redaction.IRedactor inner, string secret) : Tenet.Core.Redaction.IRedactor
    {
        public Tenet.Core.Redaction.Redacted<string> Redact(string text) => inner.Redact(text == secret ? "[REDACTED:extra]" : text);
    }

    // Replaces the rule's pattern text with the fix text, as ast-grep would with a fix template and no meta variables.
    private sealed class FakeFixApplier : IFixApplier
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
    private sealed class FakeConflictChecker : IRuleConflictChecker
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
}
