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
    private static readonly IFixApplier NoFixes = new ScriptedFixes(_ => throw new InvalidOperationException("No fix is applied without a fix."));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR18_ARuleThatHitsEveryInvalidCaseAndNoValidCase_Passes()
    {
        var engine = new ScriptedEngine(snippet => snippet.StartsWith("db.", StringComparison.Ordinal) ? [new Hit("no-db", "", 1)] : []);

        var outcome = (await new RuleTester(engine, NoFixes).TestAsync(Rule, null, Tests(["ok();"], ["db.a();", "db.b();"]), Token)).Value;

        Assert.True(outcome.Passed);
        Assert.Equal(("no-db", 1, 2), (outcome.RuleId, outcome.ValidCases, outcome.InvalidCases));
        Assert.Equal(["ok();", "db.a();", "db.b();"], engine.Snippets);
        Assert.Equal(1, engine.Validations);
    }

    [Fact]
    public async Task FR18_AMissedInvalidCase_AndAHitValidCase_AreProblems_ByListAndIndex()
    {
        var engine = new ScriptedEngine(snippet => snippet is "db.a();" or "bad();" ? [new Hit("no-db", "", 1)] : []);

        var outcome = (await new RuleTester(engine, NoFixes).TestAsync(Rule, null, Tests(["ok();", "bad();"], ["db.a();", "db.b();"]), Token)).Value;

        Assert.False(outcome.Passed);
        Assert.Equal(["valid case 2 is hit", "invalid case 2 is not hit"], outcome.Problems);
    }

    // Only hits of this rule count.
    [Fact]
    public async Task FR18_AHitOfAnotherRule_DoesNotCount()
    {
        var engine = new ScriptedEngine(_ => [new Hit("other", "", 1)]);

        var outcome = (await new RuleTester(engine, NoFixes).TestAsync(Rule, null, Tests(["ok();"], ["db.a();"]), Token)).Value;

        Assert.Equal(["invalid case 1 is not hit"], outcome.Problems);
    }

    [Fact]
    public async Task FR18_ARuleTheEngineRejects_FailsItsTest_WithoutRunningCases()
    {
        var engine = new ScriptedEngine(_ => []) { Validation = Result.Failure(new Error(ErrorCode.RuleInvalid, "Cannot parse rule.")) };

        var outcome = (await new RuleTester(engine, NoFixes).TestAsync(Rule, null, Tests([], ["db.a();"]), Token)).Value;

        Assert.Equal(["the check engine rejects the rule: Cannot parse rule."], outcome.Problems);
        Assert.Empty(engine.Snippets);
    }

    [Fact]
    public async Task AnyOtherEngineFailure_IsTheResultsFailure()
    {
        var engine = new ScriptedEngine(_ => []) { SnippetFailure = new Error(ErrorCode.Timeout, "ast-grep timed out.") };

        var result = await new RuleTester(engine, NoFixes).TestAsync(Rule, null, Tests([], ["db.a();"]), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
    }

    [Fact]
    public async Task AValidationFailureOtherThanRejection_IsTheResultsFailure()
    {
        var engine = new ScriptedEngine(_ => []) { Validation = Result.Failure(new Error(ErrorCode.ProcessStartFailed, "Could not start.")) };

        var result = await new RuleTester(engine, NoFixes).TestAsync(Rule, null, Tests([], ["db.a();"]), Token);

        Assert.Equal(ErrorCode.ProcessStartFailed, result.Error.Code);
    }

    // FR-18 acceptance (SPEC.md §10): the test fails when the rule is edited to stop matching an invalid case. Runs the
    // real pinned ast-grep (R-TEST-6).
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FR18_WithTheRealEngine_ARuleEditedToStopMatchingAnInvalidCase_Fails()
    {
        var tester = RealTester();
        var tests = Tests(["orderRepository.list();\n"], ["db.query(1);\n", "db.list();\n"]);

        var before = (await tester.TestAsync(Rule, null, tests, Token)).Value;
        var edited = PinnedAstGrep.Rule("no-db", """{"pattern": "db.query($$$)"}""");
        var after = (await tester.TestAsync(edited, null, tests, Token)).Value;
        var rejected = (await tester.TestAsync(PinnedAstGrep.Rule("no-db", """{"pattern": "db.query(", "kind": 3}"""), null, tests, Token)).Value;

        Assert.True(before.Passed, string.Join("; ", before.Problems));
        Assert.Equal(["invalid case 2 is not hit"], after.Problems);
        Assert.False(rejected.Passed);
    }

    // SPEC.md §7.19 step 3: the fix is applied to every invalid case, and the fixed code must not be hit.
    [Fact]
    public async Task FR24_AFixWhoseFixedCodeIsNoLongerHit_Passes()
    {
        var engine = new ScriptedEngine(snippet => snippet.StartsWith("db.", StringComparison.Ordinal) ? [new Hit("no-db", "", 1)] : []);
        var fixes = new ScriptedFixes(snippet => "repo." + snippet[3..]);

        var outcome = (await new RuleTester(engine, fixes).TestAsync(Rule, "repo.$METHOD()", Tests(["ok();"], ["db.a();", "db.b();"]), Token)).Value;

        Assert.True(outcome.Passed, string.Join("; ", outcome.Problems));
        Assert.Equal(["db.a();", "db.b();"], fixes.Snippets);
        Assert.All(fixes.Fixes, fix => Assert.Equal("repo.$METHOD()", fix));
        Assert.Equal(["ok();", "db.a();", "repo.a();", "db.b();", "repo.b();"], engine.Snippets);
    }

    [Fact]
    public async Task FR24_AFixThatLeavesAHit_FailsTheTest_NamingTheCase()
    {
        var engine = new ScriptedEngine(snippet => snippet.Contains("db.", StringComparison.Ordinal) ? [new Hit("no-db", "", 1)] : []);
        var fixes = new ScriptedFixes(snippet => snippet == "db.b();" ? "x(db.b());" : "ok();");

        var outcome = (await new RuleTester(engine, fixes).TestAsync(Rule, "x($$$)", Tests([], ["db.a();", "db.b();"]), Token)).Value;

        Assert.Equal(["invalid case 2 is still hit after its fix"], outcome.Problems);
    }

    // The fix is applied only to an invalid case the rule hits, and never to a valid case.
    [Fact]
    public async Task FR24_TheFixIsNotApplied_ToValidCases_OrToAMissedInvalidCase()
    {
        var engine = new ScriptedEngine(snippet => snippet == "db.a();" ? [new Hit("no-db", "", 1)] : []);
        var fixes = new ScriptedFixes(_ => "ok();");

        var outcome = (await new RuleTester(engine, fixes).TestAsync(Rule, "ok()", Tests(["ok();"], ["db.a();", "db.b();"]), Token)).Value;

        Assert.Equal(["invalid case 2 is not hit"], outcome.Problems);
        Assert.Equal(["db.a();"], fixes.Snippets);
    }

    [Fact]
    public async Task FR24_AFixTheEngineRejects_FailsTheTest_AndAnyOtherFixFailure_IsTheResultsFailure()
    {
        var engine = new ScriptedEngine(_ => [new Hit("no-db", "", 1)]);

        var rejected = (await new RuleTester(engine, new ScriptedFixes(_ => "x") { Failure = new Error(ErrorCode.RuleInvalid, "Undefined meta var") })
            .TestAsync(Rule, "$B", Tests([], ["db.a();"]), Token)).Value;
        var failed = await new RuleTester(engine, new ScriptedFixes(_ => "x") { Failure = new Error(ErrorCode.Timeout, "t") })
            .TestAsync(Rule, "x", Tests([], ["db.a();"]), Token);

        Assert.Equal(["the check engine rejects the fix: Undefined meta var"], rejected.Problems);
        Assert.Equal(ErrorCode.Timeout, failed.Error.Code);
    }

    // A fix that makes a case larger than the engine's 1 MiB snippet limit is a problem of that rule, as in the fix
    // validation ("too large to check"); it does not stop the run, and the oversized code never reaches the engine.
    [Fact]
    public async Task FR24_AFixThatMakesACaseTooLargeToCheck_IsAProblemOfTheRule()
    {
        var engine = new ScriptedEngine(snippet => snippet.StartsWith("db.", StringComparison.Ordinal) ? [new Hit("no-db", "", 1)] : []);
        var fixes = new ScriptedFixes(snippet => snippet == "db.a();" ? new string('a', ICheckEngine.MaxSnippetBytes + 1) : "ok();");

        var outcome = await new RuleTester(engine, fixes).TestAsync(Rule, "$$$", Tests([], ["db.a();", "db.b();"]), Token);

        Assert.Equal(["invalid case 1 is too large to check after its fix"], outcome.Value.Problems);
        Assert.All(engine.Snippets, snippet => Assert.True(snippet.Length <= ICheckEngine.MaxSnippetBytes));
        Assert.Equal(["db.a();", "db.b();"], fixes.Snippets);
    }

    // FR-24 with the real pinned ast-grep (R-TEST-6): a fix that turns the code into what the rule no longer matches
    // passes; one that keeps the matched call fails.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FR24_WithTheRealEngine_AFixThatLeavesAHit_FailsTheTest()
    {
        var tester = RealTester();
        var tests = Tests(["orderRepository.list();\n"], ["db.query(1);\n", "db.list();\n"]);

        var good = (await tester.TestAsync(Rule, "orderRepository.$METHOD($$$)", tests, Token)).Value;
        var bad = (await tester.TestAsync(Rule, "log(db.$METHOD())", tests, Token)).Value;

        Assert.True(good.Passed, string.Join("; ", good.Problems));
        Assert.Equal(["invalid case 1 is still hit after its fix", "invalid case 2 is still hit after its fix"], bad.Problems);
    }

    private static RuleTester RealTester()
    {
        var runner = new Tenet.Core.Processes.TimeoutProcessRunner(new Tenet.Core.Processes.SystemProcessRunner(), TimeSpan.FromSeconds(60));
        return new RuleTester(
            new Tenet.Checks.AstGrep.AstGrepCheckEngine(runner, PinnedAstGrep.Paths), new Tenet.Checks.AstGrep.AstGrepFixApplier(runner, PinnedAstGrep.Paths));
    }

    private sealed class ScriptedFixes(Func<string, string> fixedCode) : IFixApplier
    {
        public Error? Failure { get; init; }

        public List<string> Snippets { get; } = [];

        public List<string> Fixes { get; } = [];

        public Task<Result<string>> ApplyToSnippetAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken)
        {
            Snippets.Add(snippet);
            Fixes.Add(fix);
            return Task.FromResult(Failure is { } failure ? Result<string>.Failure(failure) : Result<string>.Success(fixedCode(snippet)));
        }

        // Rule tests apply fixes to whole cases only.
        public Task<Result<IReadOnlyList<FixReplacement>>> FindReplacementsAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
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
