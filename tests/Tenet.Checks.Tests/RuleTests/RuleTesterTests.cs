using Tenet.Checks.RuleTests;
using Tenet.Checks.Tests.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.RuleTests;

// SPEC.md §5.4 and DECISIONS P3-3 (c): a rule passes when it hits every invalid case and no valid case. Each case runs on
// its own as a snippet; a rule the engine rejects fails its test; any other engine failure stops the run.
public sealed class RuleTesterTests
{
    private static readonly RuleCheck Rule = PinnedAstGrep.Rule("no-db", """{"pattern": "db.$METHOD($$$)"}""");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR18_ARuleThatHitsEveryInvalidCaseAndNoValidCase_Passes()
    {
        var engine = new ScriptedEngine(snippet => snippet.StartsWith("db.", StringComparison.Ordinal) ? [new Hit("no-db", "", 1)] : []);

        var outcome = (await new RuleTester(engine).TestAsync(Rule, Tests(["ok();"], ["db.a();", "db.b();"]), Token)).Value;

        Assert.True(outcome.Passed);
        Assert.Equal(("no-db", 1, 2), (outcome.RuleId, outcome.ValidCases, outcome.InvalidCases));
        Assert.Equal(["ok();", "db.a();", "db.b();"], engine.Snippets);
        Assert.Equal(1, engine.Validations);
    }

    [Fact]
    public async Task FR18_AMissedInvalidCase_AndAHitValidCase_AreProblems_ByListAndIndex()
    {
        var engine = new ScriptedEngine(snippet => snippet is "db.a();" or "bad();" ? [new Hit("no-db", "", 1)] : []);

        var outcome = (await new RuleTester(engine).TestAsync(Rule, Tests(["ok();", "bad();"], ["db.a();", "db.b();"]), Token)).Value;

        Assert.False(outcome.Passed);
        Assert.Equal(["valid case 2 is hit", "invalid case 2 is not hit"], outcome.Problems);
    }

    // Only hits of this rule count.
    [Fact]
    public async Task FR18_AHitOfAnotherRule_DoesNotCount()
    {
        var engine = new ScriptedEngine(_ => [new Hit("other", "", 1)]);

        var outcome = (await new RuleTester(engine).TestAsync(Rule, Tests(["ok();"], ["db.a();"]), Token)).Value;

        Assert.Equal(["invalid case 1 is not hit"], outcome.Problems);
    }

    [Fact]
    public async Task FR18_ARuleTheEngineRejects_FailsItsTest_WithoutRunningCases()
    {
        var engine = new ScriptedEngine(_ => []) { Validation = Result.Failure(new Error(ErrorCode.RuleInvalid, "Cannot parse rule.")) };

        var outcome = (await new RuleTester(engine).TestAsync(Rule, Tests([], ["db.a();"]), Token)).Value;

        Assert.Equal(["the check engine rejects the rule: Cannot parse rule."], outcome.Problems);
        Assert.Empty(engine.Snippets);
    }

    [Fact]
    public async Task AnyOtherEngineFailure_IsTheResultsFailure()
    {
        var engine = new ScriptedEngine(_ => []) { SnippetFailure = new Error(ErrorCode.Timeout, "ast-grep timed out.") };

        var result = await new RuleTester(engine).TestAsync(Rule, Tests([], ["db.a();"]), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
    }

    [Fact]
    public async Task AValidationFailureOtherThanRejection_IsTheResultsFailure()
    {
        var engine = new ScriptedEngine(_ => []) { Validation = Result.Failure(new Error(ErrorCode.ProcessStartFailed, "Could not start.")) };

        var result = await new RuleTester(engine).TestAsync(Rule, Tests([], ["db.a();"]), Token);

        Assert.Equal(ErrorCode.ProcessStartFailed, result.Error.Code);
    }

    // FR-18 acceptance (SPEC.md §10): the test fails when the rule is edited to stop matching an invalid case. Runs the
    // real pinned ast-grep (R-TEST-6).
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FR18_WithTheRealEngine_ARuleEditedToStopMatchingAnInvalidCase_Fails()
    {
        var tester = new RuleTester(new Tenet.Checks.AstGrep.AstGrepCheckEngine(
            new Tenet.Core.Processes.TimeoutProcessRunner(new Tenet.Core.Processes.SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths));
        var tests = Tests(["orderRepository.list();\n"], ["db.query(1);\n", "db.list();\n"]);

        var before = (await tester.TestAsync(Rule, tests, Token)).Value;
        var edited = PinnedAstGrep.Rule("no-db", """{"pattern": "db.query($$$)"}""");
        var after = (await tester.TestAsync(edited, tests, Token)).Value;
        var rejected = (await tester.TestAsync(PinnedAstGrep.Rule("no-db", """{"pattern": "db.query(", "kind": 3}"""), tests, Token)).Value;

        Assert.True(before.Passed, string.Join("; ", before.Problems));
        Assert.Equal(["invalid case 2 is not hit"], after.Problems);
        Assert.False(rejected.Passed);
    }

    private static RuleTestFile Tests(IReadOnlyList<string> valid, IReadOnlyList<string> invalid) => new("no-db", valid, invalid);

    private sealed class ScriptedEngine(Func<string, IReadOnlyList<Hit>> hits) : ICheckEngine
    {
        public Result Validation { get; init; } = Result.Success();

        public Error? SnippetFailure { get; init; }

        public List<string> Snippets { get; } = [];

        public int Validations { get; private set; }

        public string Name => "scripted";

        public Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken)
        {
            Validations++;
            return Task.FromResult(Validation);
        }

        public Task<Result<IReadOnlyList<Hit>>> RunAsync(
            IReadOnlyList<RuleCheck> rules, string repoRoot, IReadOnlyList<string> repoRelativeFiles, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Rule tests run on snippets only.");

        public Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken)
        {
            Snippets.Add(snippet);
            Assert.Equal(["no-db"], rules.Select(rule => rule.RuleId));
            return Task.FromResult(SnippetFailure is { } failure
                ? Result<IReadOnlyList<Hit>>.Failure(failure)
                : Result<IReadOnlyList<Hit>>.Success(hits(snippet)));
        }
    }
}
