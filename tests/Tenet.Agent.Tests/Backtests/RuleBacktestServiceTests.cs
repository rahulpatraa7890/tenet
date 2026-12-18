using System.Text.Json;
using Tenet.Agent.Backtests;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Backtests;

// `tenet backtest <rule-id>` (SPEC.md §2, §7.6; DECISIONS P3-6 (k), (l)): the approved rule with that id is backtested;
// an unknown id and a rule file that does not load are setup errors; nothing is written.
public sealed class RuleBacktestServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR08_TheRuleWithThatId_IsBacktested()
    {
        var rule = Rule("no-console");
        var backtester = new FakeBacktester();

        var result = await new RuleBacktestService(new FakeRules(new RuleFileSet([Rule("other"), rule], [])), backtester).RunAsync("no-console", Token);

        Assert.True(result.IsSuccess);
        Assert.Same(FakeBacktester.Evidence, result.Value);
        Assert.Same(rule.Check, Assert.Single(backtester.Rules));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("../x")]
    [InlineData("NUL")]
    public async Task FR08_AnUnknownId_IsFileNotFound_AndNothingIsBacktested(string id)
    {
        var backtester = new FakeBacktester();

        var result = await new RuleBacktestService(new FakeRules(new RuleFileSet([Rule("other")], [])), backtester).RunAsync(id, Token);

        Assert.Equal(ErrorCode.FileNotFound, result.Error.Code);
        Assert.Empty(backtester.Rules);
    }

    // DECISIONS G3-b: an id of only digits is never a rule id, even when a rule in the set carries it.
    [Fact]
    public async Task FR08_AnIdOfOnlyDigits_IsFileNotFound_AndNothingIsBacktested()
    {
        var backtester = new FakeBacktester();

        var result = await new RuleBacktestService(new FakeRules(new RuleFileSet([Rule("2024")], [])), backtester).RunAsync("2024", Token);

        Assert.Equal(ErrorCode.FileNotFound, result.Error.Code);
        Assert.Empty(backtester.Rules);
    }

    [Fact]
    public async Task FR08_ARuleFileThatDoesNotLoad_IsAConfigError_WithItsReason()
    {
        var failure = new Error(ErrorCode.PathIsLink, ".tenet/rules/no-console.yml: the file is a link, which Tenet does not read (FR-19).");
        var unrelated = new RuleFileFailure("no-console-two", new Error(ErrorCode.ConfigInvalid, ".tenet/rules/no-console-two.yml: bad."));
        var unnamed = new RuleFileFailure(null, new Error(ErrorCode.ConfigInvalid, ".tenet/rules/Bad Name.yml: not a rule id."));

        var result = await new RuleBacktestService(
            new FakeRules(new RuleFileSet([], [unrelated, unnamed, new RuleFileFailure("no-console", failure)])), new FakeBacktester()).RunAsync("no-console", Token);

        Assert.Equal(new Error(ErrorCode.ConfigInvalid, failure.Message), result.Error);
    }

    [Fact]
    public async Task FR08_ARulesFolderThatDoesNotLoad_IsAConfigError()
    {
        var failure = new Error(ErrorCode.PathIsLink, ".tenet or .tenet/rules is a link.");

        var result = await new RuleBacktestService(new FakeRules(Result<RuleFileSet>.Failure(failure)), new FakeBacktester()).RunAsync("no-console", Token);

        Assert.Equal(new Error(ErrorCode.ConfigInvalid, failure.Message), result.Error);
    }

    [Fact]
    public async Task FR08_ABacktestFailure_IsReturnedAsItIs()
    {
        var failure = new Error(ErrorCode.GitFailed, "git log failed.");

        var result = await new RuleBacktestService(new FakeRules(new RuleFileSet([Rule("no-console")], [])), new FakeBacktester(failure)).RunAsync("no-console", Token);

        Assert.Equal(failure, result.Error);
    }

    private static RuleFile Rule(string id)
    {
        using var document = JsonDocument.Parse("""{"pattern": "console.log($$$)"}""");
        return new RuleFile(
            id, "No console.", "Logs go through the logger.", RuleMode.Warn, [], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 11),
            new RuleCheck(id, "typescript", ["src/**"], document.RootElement.Clone()), null, "Use the logger.");
    }

    private sealed class FakeRules(Result<RuleFileSet> set) : IRuleFileStore
    {
        public FakeRules(RuleFileSet set)
            : this(Result<RuleFileSet>.Success(set))
        {
        }

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(set);

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet backtest never writes a rule file (DECISIONS P3-6 (k)).");

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet backtest reads no rule test file.");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet backtest reads no rule test file.");

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet backtest never writes a rule test file (DECISIONS P3-6 (k)).");
    }

    private sealed class FakeBacktester(Error? failure = null) : IBacktester
    {
        public static BacktestEvidence Evidence { get; } = BacktestEvidence.Create(new BacktestWindow(0, 200, false, 0, 0), [], []);

        public List<RuleCheck> Rules { get; } = [];

        public Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken)
        {
            Rules.Add(rule);
            return Task.FromResult(failure is null ? Result<BacktestEvidence>.Success(Evidence) : Result<BacktestEvidence>.Failure(failure));
        }
    }
}
