using System.Text.Json;
using Tenet.Checks.RuleTests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.RuleTests;

// SPEC.md §5.4 and DECISIONS P3-3 (b): every loaded rule is tested, also in mode off; a rule without a test file and a
// test file without a rule fail; a file that does not load is reported and the other rules are still tested.
public sealed class RuleTestSuiteTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR18_EveryRuleWithPassingTests_Passes_InIdOrder()
    {
        var store = new FakeStore { Rules = [Rule("b-rule"), Rule("a-rule", RuleMode.Off)], Tests = [Tests("a-rule"), Tests("b-rule")] };
        var tester = new FakeTester();

        var report = (await new RuleTestSuite(store, tester).RunAsync(null, Token)).Value;

        Assert.True(report.Passed);
        Assert.Equal(["a-rule", "b-rule"], report.Rules.Select(outcome => outcome.RuleId));
        Assert.Equal(["a-rule", "b-rule"], tester.Tested);
        Assert.Empty(report.RuleFileProblems);
        Assert.Empty(report.TestProblems);
    }

    [Fact]
    public async Task FR18_NoRulesAndNoTestFiles_Passes_WithoutRunningTheEngine()
    {
        var tester = new FakeTester();

        var report = (await new RuleTestSuite(new FakeStore(), tester).RunAsync(null, Token)).Value;

        Assert.True(report.Passed);
        Assert.Empty(report.Rules);
        Assert.Empty(tester.Tested);
    }

    [Fact]
    public async Task FR18_ARuleWithNoTestFile_Fails()
    {
        var store = new FakeStore { Rules = [Rule("a-rule")] };

        var report = (await new RuleTestSuite(store, new FakeTester()).RunAsync(null, Token)).Value;

        Assert.False(report.Passed);
        Assert.Equal(["no test file .tenet/rules/tests/a-rule.test.yml"], Assert.Single(report.Rules).Problems);
    }

    [Fact]
    public async Task FR18_ATestFileWithNoRule_Fails()
    {
        var store = new FakeStore { Tests = [Tests("gone-rule")] };

        var report = (await new RuleTestSuite(store, new FakeTester()).RunAsync(null, Token)).Value;

        Assert.False(report.Passed);
        Assert.Equal([".tenet/rules/tests/gone-rule.test.yml: no rule file .tenet/rules/gone-rule.yml loads for this test file."], report.TestProblems);
    }

    [Fact]
    public async Task FR18_ATestFileThatDoesNotLoad_FailsItsRule_AndTheOthersAreStillTested()
    {
        var store = new FakeStore
        {
            Rules = [Rule("a-rule"), Rule("b-rule")],
            Tests = [Tests("b-rule")],
            TestFailures = [new RuleTestFileFailure("a-rule", Invalid(".tenet/rules/tests/a-rule.test.yml: line 1, column 1: bad.")),
                new RuleTestFileFailure(null, Invalid("a file in .tenet/rules/tests is not named '<id>.test.yml'."))],
        };
        var tester = new FakeTester();

        var report = (await new RuleTestSuite(store, tester).RunAsync(null, Token)).Value;

        Assert.False(report.Passed);
        Assert.Equal([".tenet/rules/tests/a-rule.test.yml: line 1, column 1: bad."], report.Rules[0].Problems);
        Assert.True(report.Rules[1].Passed);
        Assert.Equal(["b-rule"], tester.Tested);
        Assert.Equal(["a file in .tenet/rules/tests is not named '<id>.test.yml'."], report.TestProblems);
    }

    [Fact]
    public async Task FR18_ARuleFileThatDoesNotLoad_IsReported_AndTheOthersAreStillTested()
    {
        var store = new FakeStore
        {
            Rules = [Rule("a-rule")],
            RuleFailures = [RuleFailure("bad-rule", ".tenet/rules/bad-rule.yml: line 2, column 1: unknown key.")],
            Tests = [Tests("a-rule")],
        };

        var report = (await new RuleTestSuite(store, new FakeTester()).RunAsync(null, Token)).Value;

        Assert.False(report.Passed);
        Assert.Equal([".tenet/rules/bad-rule.yml: line 2, column 1: unknown key."], report.RuleFileProblems);
        Assert.True(Assert.Single(report.Rules).Passed);
    }

    // The test file of a rule whose rule file does not load is reported once, as a rule file problem.
    [Fact]
    public async Task FR18_ATestFileOfARuleThatDoesNotLoad_IsAnOrphan()
    {
        var store = new FakeStore
        {
            RuleFailures = [RuleFailure("a-rule", ".tenet/rules/a-rule.yml: line 2, column 1: unknown key.")],
            Tests = [Tests("a-rule")],
        };

        var report = (await new RuleTestSuite(store, new FakeTester()).RunAsync(null, Token)).Value;

        Assert.False(report.Passed);
        Assert.Single(report.RuleFileProblems);
        Assert.Single(report.TestProblems);
    }

    [Fact]
    public async Task FR18_AFailingRule_FailsTheReport()
    {
        var store = new FakeStore { Rules = [Rule("a-rule")], Tests = [Tests("a-rule")] };
        var tester = new FakeTester { Problems = ["invalid case 1 is not hit"] };

        var report = (await new RuleTestSuite(store, tester).RunAsync(null, Token)).Value;

        Assert.False(report.Passed);
        Assert.Equal(["invalid case 1 is not hit"], Assert.Single(report.Rules).Problems);
    }

    [Fact]
    public async Task AnEngineFailure_StopsTheRun_AsAFailure()
    {
        var store = new FakeStore { Rules = [Rule("a-rule")], Tests = [Tests("a-rule")] };
        var tester = new FakeTester { Failure = new Error(ErrorCode.CheckEngineFailed, "ast-grep failed.") };

        var result = await new RuleTestSuite(store, tester).RunAsync(null, Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    [Fact]
    public async Task FR18_AFolderThatCannotBeLoaded_IsReported()
    {
        var rulesFolder = new FakeStore { RulesFolderFailure = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link."), Tests = [Tests("a-rule")] };
        var testsFolder = new FakeStore { Rules = [Rule("a-rule")], TestsFolderFailure = new Error(ErrorCode.PathIsLink, ".tenet/rules/tests is a link.") };

        var rules = (await new RuleTestSuite(rulesFolder, new FakeTester()).RunAsync(null, Token)).Value;
        var tests = (await new RuleTestSuite(testsFolder, new FakeTester()).RunAsync(null, Token)).Value;

        Assert.False(rules.Passed);
        Assert.Equal([".tenet/rules is a link."], rules.RuleFileProblems);
        Assert.False(tests.Passed);
        Assert.Equal([".tenet/rules/tests is a link."], tests.TestProblems);
        Assert.Empty(tests.Rules);
    }

    [Fact]
    public async Task FR18_OneRule_IsTestedAlone()
    {
        var store = new FakeStore { Rules = [Rule("a-rule"), Rule("b-rule")], Tests = [Tests("a-rule"), Tests("b-rule")] };
        var tester = new FakeTester();

        var report = (await new RuleTestSuite(store, tester).RunAsync("b-rule", Token)).Value;

        Assert.True(report.Passed);
        Assert.Equal(["b-rule"], tester.Tested);
        Assert.Equal(["b-rule"], store.LoadedOne);
    }

    [Fact]
    public async Task FR18_OneRule_WithNoTestFile_Fails()
    {
        var store = new FakeStore { Rules = [Rule("a-rule")] };

        var report = (await new RuleTestSuite(store, new FakeTester()).RunAsync("a-rule", Token)).Value;

        Assert.Equal(["no test file .tenet/rules/tests/a-rule.test.yml"], Assert.Single(report.Rules).Problems);
    }

    [Fact]
    public async Task FR18_AnUnknownRule_Fails_AndOnlyItsOwnRuleFileProblemIsShown()
    {
        var store = new FakeStore
        {
            Rules = [Rule("a-rule")],
            RuleFailures = [RuleFailure("x-rule", ".tenet/rules/x-rule.yml: line 2, column 1: unknown key."), RuleFailure("other", ".tenet/rules/other.yml: line 1, column 1: bad.")],
        };

        var report = (await new RuleTestSuite(store, new FakeTester()).RunAsync("x-rule", Token)).Value;

        Assert.False(report.Passed);
        Assert.Empty(report.Rules);
        Assert.Equal(["rule 'x-rule': no rule file .tenet/rules/x-rule.yml loads, so it was not tested."], report.TestProblems);
        Assert.Equal([".tenet/rules/x-rule.yml: line 2, column 1: unknown key."], report.RuleFileProblems);
    }

    // T3.3 review: one rule's view picks its own rule file failure by rule id, not by message text: `foo` does not show
    // the problem of `foo-bar`, and a problem that belongs to no rule file (a bad name, the folder) is kept.
    [Fact]
    public async Task FR18_OneRulesView_ShowsItsOwnFailureById_AndProblemsOfNoRuleFile()
    {
        var store = new FakeStore
        {
            RuleFailures =
            [
                RuleFailure("foo-bar", ".tenet/rules/foo-bar.yml: line 1, column 1: bad."),
                RuleFailure("foo", "foo's own problem."),
                new RuleFileFailure(null, Invalid("a file in .tenet/rules is not named '<id>.yml'.")),
            ],
        };

        var report = (await new RuleTestSuite(store, new FakeTester()).RunAsync("foo", Token)).Value;

        Assert.Equal(["foo's own problem.", "a file in .tenet/rules is not named '<id>.yml'."], report.RuleFileProblems);
    }

    // SPEC.md §5.4, §7.19 step 3: the rule tests check the rule's check.fix too.
    [Fact]
    public async Task FR24_EachRulesFix_IsPassedToItsTest()
    {
        var store = new FakeStore { Rules = [Rule("a-rule", fix: "repo.$METHOD()"), Rule("b-rule")], Tests = [Tests("a-rule"), Tests("b-rule")] };
        var tester = new FakeTester();

        await new RuleTestSuite(store, tester).RunAsync(null, Token);

        Assert.Equal(["repo.$METHOD()", null], tester.Fixes);
    }

    private static RuleFileFailure RuleFailure(string ruleId, string message) => new(ruleId, Invalid(message));

    private static Error Invalid(string message) => new(ErrorCode.ConfigInvalid, message);

    private static RuleFile Rule(string id, RuleMode mode = RuleMode.Warn, string? fix = null)
    {
        using var rule = JsonDocument.Parse("""{"pattern":"db.$METHOD($$$)"}""");
        return new RuleFile(
            id, "Summary.", "Rationale.", mode, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 11),
            new RuleCheck(id, "typescript", ["**/*.ts"], rule.RootElement.Clone()), fix, "Message.");
    }

    private static RuleTestFile Tests(string id) => new(id, ["ok();"], ["db.a();"]);

    private sealed class FakeTester : IRuleTester
    {
        public List<string> Tested { get; } = [];

        public IReadOnlyList<string> Problems { get; init; } = [];

        public Error? Failure { get; init; }

        public List<string?> Fixes { get; } = [];

        public Task<Result<RuleTestOutcome>> TestAsync(RuleCheck rule, string? fix, RuleTestFile tests, CancellationToken cancellationToken)
        {
            Tested.Add(rule.RuleId);
            Fixes.Add(fix);
            Assert.Equal(rule.RuleId, tests.Id);
            return Task.FromResult(Failure is { } failure
                ? Result<RuleTestOutcome>.Failure(failure)
                : Result<RuleTestOutcome>.Success(new RuleTestOutcome(rule.RuleId, tests.Valid.Count, tests.Invalid.Count, Problems)));
        }
    }

    private sealed class FakeStore : IRuleFileStore
    {
        public IReadOnlyList<RuleFile> Rules { get; init; } = [];

        public IReadOnlyList<RuleFileFailure> RuleFailures { get; init; } = [];

        public IReadOnlyList<RuleTestFile> Tests { get; init; } = [];

        public IReadOnlyList<RuleTestFileFailure> TestFailures { get; init; } = [];

        public Error? RulesFolderFailure { get; init; }

        public Error? TestsFolderFailure { get; init; }

        public List<string> LoadedOne { get; } = [];

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult(RulesFolderFailure is { } failure
                ? Result<RuleFileSet>.Failure(failure)
                : Result<RuleFileSet>.Success(new RuleFileSet(Rules, RuleFailures)));

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new InvalidOperationException("Rule tests write nothing.");

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken)
        {
            LoadedOne.Add(ruleId);
            if (TestsFolderFailure is { } failure)
            {
                return Task.FromResult(Result<RuleTestFile?>.Failure(failure));
            }

            return Task.FromResult(TestFailures.FirstOrDefault(item => item.RuleId == ruleId) is { } failed
                ? Result<RuleTestFile?>.Failure(failed.Error)
                : Result<RuleTestFile?>.Success(Tests.FirstOrDefault(tests => tests.Id == ruleId)));
        }

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(TestsFolderFailure is { } failure
                ? Result<RuleTestFileSet>.Failure(failure)
                : Result<RuleTestFileSet>.Success(new RuleTestFileSet(Tests, TestFailures)));

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Rule tests write nothing.");
    }
}
