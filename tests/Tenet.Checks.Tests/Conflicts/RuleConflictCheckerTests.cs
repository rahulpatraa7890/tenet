using System.Text.Json;
using Tenet.Checks.Conflicts;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.Conflicts;

/// <summary>The conflict check of SPEC.md §7.7 (DECISIONS P3-8), with a recording engine and a fixed rule set.</summary>
public sealed class RuleConflictCheckerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR09_AValidExampleThatAnApprovedRuleHits_IsAConflict()
    {
        var engine = new RecordingEngine((rules, snippet) => snippet == "bad();" ? [new Hit("no-bad", string.Empty, 1)] : []);
        var checker = Checker([Rule("no-bad", RuleMode.Warn)], engine);

        var result = await checker.FindAsync("typescript", Examples("fine();", "bad();"), Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([new RuleConflict("no-bad", 1, 1)], result.Value);
    }

    [Fact]
    public async Task FR09_ExamplesNoRuleHits_HaveNoConflict()
    {
        var checker = Checker([Rule("no-bad", RuleMode.Block)], new RecordingEngine((_, _) => []));

        var result = await checker.FindAsync("typescript", Examples("fine();"), Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task FR09_OnlyRulesOfTheCandidatesLanguage_InShadowWarnOrBlock_Run()
    {
        var engine = new RecordingEngine((_, _) => []);
        var checker = Checker(
            [
                Rule("shadow-ts", RuleMode.Shadow),
                Rule("warn-ts", RuleMode.Warn),
                Rule("block-ts", RuleMode.Block),
                Rule("off-ts", RuleMode.Off),
                Rule("block-py", RuleMode.Block, "python"),
                Rule("block-tsx", RuleMode.Block, "tsx"),
            ],
            engine);

        await checker.FindAsync("typescript", Examples("x();"), Token);

        var run = Assert.Single(engine.Runs);
        Assert.Equal(["shadow-ts", "warn-ts", "block-ts"], run.Rules.Select(rule => rule.RuleId));
        Assert.Equal("x();", run.Snippet);
    }

    [Fact]
    public async Task FR09_EachValidExample_IsOneEngineRun_WithAllMatchingRules()
    {
        var engine = new RecordingEngine((_, _) => []);
        var checker = Checker([Rule("a", RuleMode.Warn), Rule("b", RuleMode.Block)], engine);

        await checker.FindAsync("typescript", Examples("one();", "two();", "three();"), Token);

        Assert.Equal(["one();", "two();", "three();"], engine.Runs.Select(run => run.Snippet));
        Assert.All(engine.Runs, run => Assert.Equal(["a", "b"], run.Rules.Select(rule => rule.RuleId)));
    }

    [Fact]
    public async Task FR09_NoValidExamples_IsNoConflict_WithoutLoadingOrRunning()
    {
        var engine = new RecordingEngine((_, _) => throw new InvalidOperationException("must not run"));
        var store = new FixedStore(Result<RuleFileSet>.Success(new RuleFileSet([Rule("a", RuleMode.Warn)], [])));

        var result = await new RuleConflictChecker(store, engine).FindAsync("typescript", [], Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
        Assert.Equal(0, store.Loads);
        Assert.Empty(engine.Runs);
    }

    // P3-8: a language that is not a canonical ast-grep name would match no rule and pass silently; it is refused.
    [Theory]
    [InlineData("ts")]
    [InlineData("TypeScript")]
    [InlineData("")]
    [InlineData("secret-token-value")]
    public async Task FR09_AnUnknownLanguage_IsRefused_WithoutEchoingIt(string language)
    {
        var engine = new RecordingEngine((_, _) => []);
        var store = new FixedStore(Result<RuleFileSet>.Success(new RuleFileSet([Rule("a", RuleMode.Warn)], [])));

        var result = await new RuleConflictChecker(store, engine).FindAsync(language, Examples("x();"), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, result.Error.Code);
        Assert.DoesNotContain("secret-token-value", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(0, store.Loads);
        Assert.Empty(engine.Runs);
    }

    [Fact]
    public async Task FR09_NoRuleOfTheLanguage_IsNoConflict_WithoutRunningTheEngine()
    {
        var engine = new RecordingEngine((_, _) => throw new InvalidOperationException("must not run"));
        var checker = Checker([Rule("py", RuleMode.Block, "python"), Rule("off", RuleMode.Off)], engine);

        var result = await checker.FindAsync("typescript", Examples("x();"), Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
        Assert.Empty(engine.Runs);
    }

    [Fact]
    public async Task FR09_Conflicts_AreSortedByExampleThenLineThenRuleId()
    {
        var engine = new RecordingEngine((_, snippet) => snippet == "first"
            ? [new Hit("b", string.Empty, 2), new Hit("a", string.Empty, 2), new Hit("c", string.Empty, 1)]
            : [new Hit("a", string.Empty, 1)]);
        var checker = Checker([Rule("a", RuleMode.Warn), Rule("b", RuleMode.Warn), Rule("c", RuleMode.Warn)], engine);

        var result = await checker.FindAsync("typescript", Examples("second", "first"), Token);

        Assert.Equal(
            [new RuleConflict("a", 0, 1), new RuleConflict("c", 1, 1), new RuleConflict("a", 1, 2), new RuleConflict("b", 1, 2)],
            result.Value);
    }

    [Fact]
    public async Task FR09_RuleFilesThatDoNotLoad_AreSkipped()
    {
        var engine = new RecordingEngine((_, _) => []);
        var store = new FixedStore(Result<RuleFileSet>.Success(new RuleFileSet(
            [Rule("loads", RuleMode.Warn)],
            [new RuleFileFailure("broken", new Error(ErrorCode.ConfigInvalid, "broken.yml is not a rule file."))])));

        var result = await new RuleConflictChecker(store, engine).FindAsync("typescript", Examples("x();"), Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(["loads"], Assert.Single(engine.Runs).Rules.Select(rule => rule.RuleId));
    }

    [Fact]
    public async Task FR09_ARulesFolderFailure_IsReturned_SoApprovalIsRefused()
    {
        var failure = new Error(ErrorCode.ConfigInvalid, "The rules folder is a link.");
        var engine = new RecordingEngine((_, _) => []);

        var result = await new RuleConflictChecker(new FixedStore(Result<RuleFileSet>.Failure(failure)), engine)
            .FindAsync("typescript", Examples("x();"), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(failure, result.Error);
        Assert.Empty(engine.Runs);
    }

    [Theory]
    [InlineData(ErrorCode.CheckEngineFailed)]
    [InlineData(ErrorCode.RuleInvalid)]
    public async Task FR09_AnEngineFailure_IsReturned_SoApprovalIsRefused(ErrorCode code)
    {
        var failure = new Error(code, "Rule 'a' is too large to pass to ast-grep.");
        var engine = new RecordingEngine((_, _) => [], failure);
        var checker = Checker([Rule("a", RuleMode.Warn)], engine);

        var result = await checker.FindAsync("typescript", Examples("one();", "two();"), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(failure, result.Error);
        Assert.Single(engine.Runs);
    }

    private static RuleConflictChecker Checker(IReadOnlyList<RuleFile> rules, ICheckEngine engine) =>
        new(new FixedStore(Result<RuleFileSet>.Success(new RuleFileSet(rules, []))), engine);

    private static IReadOnlyList<Redacted<string>> Examples(params string[] code)
    {
        var redactor = Redactor.Create([]).Value;
        return [.. code.Select(redactor.Redact)];
    }

    private static RuleFile Rule(string id, RuleMode mode, string language = "typescript")
    {
        using var rule = JsonDocument.Parse("""{"pattern":"bad()"}""");
        return new RuleFile(
            id, "s", "r", mode, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 11),
            new RuleCheck(id, language, ["src/**/*.ts"], rule.RootElement.Clone()), null, "m");
    }

    private sealed class FixedStore(Result<RuleFileSet> loaded) : IRuleFileStore
    {
        public int Loads { get; private set; }

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken)
        {
            Loads++;
            return Task.FromResult(loaded);
        }

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check only reads");

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check reads only rule files");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check reads only rule files");

        public Task<Result> SaveTestsAsync(
            string ruleId,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> valid,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> invalid,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check only reads");
    }

    private sealed class RecordingEngine(Func<IReadOnlyList<RuleCheck>, string, IReadOnlyList<Hit>> hits, Error? failure = null)
        : ICheckEngine
    {
        public List<(IReadOnlyList<RuleCheck> Rules, string Snippet)> Runs { get; } = [];

        public string Name => "recording";

        public Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check does not validate");

        public Task<Result<IReadOnlyList<Hit>>> RunAsync(
            IReadOnlyList<RuleCheck> rules, string repoRoot, IReadOnlyList<string> repoRelativeFiles, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check runs on snippets only");

        public Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken)
        {
            Runs.Add((rules, snippet));
            return Task.FromResult(failure is null
                ? Result<IReadOnlyList<Hit>>.Success(hits(rules, snippet))
                : Result<IReadOnlyList<Hit>>.Failure(failure));
        }
    }
}
