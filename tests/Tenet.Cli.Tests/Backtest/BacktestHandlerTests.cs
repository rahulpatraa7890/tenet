using System.Text.Json;
using Tenet.Agent.Backtests;
using Tenet.Cli.Backtest;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Backtest;

// SPEC.md §7.6 (DECISIONS P3-6 (l)): a git failure or a timeout is exit 1; every printed message is escaped (R-SEC-9).
public sealed class BacktestHandlerTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("tenet-tests-backtest-").FullName;

    public BacktestHandlerTests()
    {
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        Directory.CreateDirectory(Path.Combine(root, ".tenet"));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData(ErrorCode.GitFailed)]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.ProcessOutputTooLarge)]
    [InlineData(ErrorCode.CheckEngineFailed)]
    [InlineData(ErrorCode.RuleInvalid)]
    public async Task FR08_AGitOrCheckEngineFailureOrATimeout_ExitsOne(ErrorCode code)
    {
        var (exitCode, stdout, stderr) = await RunAsync(new Error(code, "git log failed."));

        Assert.Equal((1, "", "tenet: backtest failed: git log failed.\n"), (exitCode, stdout, stderr));
    }

    [Fact]
    public async Task FR08_AFailureMessage_IsEscaped()
    {
        var (_, _, stderr) = await RunAsync(new Error(ErrorCode.GitFailed, "bad \u001b[2J path\nnext"));

        Assert.Equal("tenet: backtest failed: bad \\x1B[2J path\\x0Anext\n", stderr);
    }

    // DECISIONS P3-6b (d), (f): a busy database is exit 1; a database newer than Tenet, a refused database (ConfigInvalid), an
    // unknown or undecided candidate are exit 2; so is a linked database (PathIsLink; owner, 2026-12-12). Any other failure is
    // exit 1. The rule's service is not used.
    [Theory]
    [InlineData(ErrorCode.DatabaseBusy, 1)]
    [InlineData(ErrorCode.PathIsLink, 2)]
    [InlineData(ErrorCode.DatabaseNewerThanTenet, 2)]
    [InlineData(ErrorCode.ConfigInvalid, 2)]
    [InlineData(ErrorCode.TransitionNotAllowed, 2)]
    [InlineData(ErrorCode.FileNotFound, 2)]
    public async Task FR08_ACandidateFailure_ExitsByItsCode(ErrorCode code, int expected)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var service = new RuleBacktestService(new OneRule(), new FailingBacktester(new Error(ErrorCode.GitFailed, "the rule path was taken.")));
        var handler = new BacktestHandler(
            stdout,
            stderr,
            () => root,
            _ => Result<BacktestGraph>.Success(new BacktestGraph(
                service, _ => Task.FromResult(Result<CandidateBacktestService>.Failure(new Error(code, "database refused."))), new Nothing())));

        var exitCode = await handler.RunAsync("12", TestContext.Current.CancellationToken);

        Assert.Equal((expected, "", "tenet: backtest failed: database refused.\n"), (exitCode, stdout.ToString(), stderr.ToString()));
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(Error failure)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var service = new RuleBacktestService(new OneRule(), new FailingBacktester(failure));
        var handler = new BacktestHandler(stdout, stderr, () => root, _ => Result<BacktestGraph>.Success(new BacktestGraph(service, _ => throw new InvalidOperationException("no candidate here."), new Nothing())));
        var exitCode = await handler.RunAsync("no-console", TestContext.Current.CancellationToken);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed class OneRule : IRuleFileStore
    {
        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken)
        {
            using var document = JsonDocument.Parse("""{"pattern": "console.log($$$)"}""");
            var rule = new RuleFile(
                "no-console", "No console.", "Use the logger.", RuleMode.Warn, [], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 11),
                new RuleCheck("no-console", "typescript", ["src/**"], document.RootElement.Clone()), null, "Use the logger.");
            return Task.FromResult(Result<RuleFileSet>.Success(new RuleFileSet([rule], [])));
        }

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<Result> SaveTestsAsync(
            string ruleId,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> valid,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> invalid,
            CancellationToken cancellationToken) => throw new InvalidOperationException();
    }

    private sealed class FailingBacktester(Error failure) : IBacktester
    {
        public Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken) =>
            Task.FromResult(Result<BacktestEvidence>.Failure(failure));
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
