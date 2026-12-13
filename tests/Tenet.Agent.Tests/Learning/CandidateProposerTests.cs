using Microsoft.Extensions.Logging;
using Tenet.Agent.Learning;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §9 "Rule generation in learn" (FR-7, FR-8; DECISIONS P3-7): every proposed cluster without a candidate,
// oldest first, runs generate → backtest → C5 labels → store, one cluster at a time; not_expressible is counted and the
// run goes on; NoInvalidExample is logged and skipped; a used-up budget stops cleanly; any other failure stops the run;
// a rule id in use gets a suffix; the lease is renewed before each backtest. The steps are fakes; the lease is real.
public sealed class CandidateProposerTests : IAsyncLifetime
{
    private readonly List<string> steps = [];
    private readonly RecordingLogger logger = new();

    private LeaseFixture fixture = null!;
    private LearnLease lease = null!;
    private CandidateFakes.Clusters clusters = null!;
    private CandidateFakes.Generator generator = null!;
    private CandidateFakes.Backtester backtester = null!;
    private CandidateFakes.Judge judge = null!;
    private CandidateFakes.Candidates candidates = null!;
    private CandidateFakes.RuleFiles ruleFiles = null!;

    public async ValueTask InitializeAsync()
    {
        fixture = await LeaseFixture.CreateAsync();
        lease = fixture.NewLease();
        Assert.True((await lease.TakeAsync(Token)).Value);
        clusters = new CandidateFakes.Clusters(steps);
        generator = new CandidateFakes.Generator(steps);
        backtester = new CandidateFakes.Backtester(steps);
        judge = new CandidateFakes.Judge(steps);
        candidates = new CandidateFakes.Candidates(steps);
        ruleFiles = new CandidateFakes.RuleFiles();
    }

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR07_EachClusterOldestFirst_IsGenerated_Backtested_Labelled_AndStored()
    {
        Awaiting(4, 9);
        Generates(4, "use-const");
        Generates(9, "no-eval");

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(
            [
                "list",
                "generate 4", "backtest use-const", "label Summary of use-const.", "store 4 use-const",
                "generate 9", "backtest no-eval", "label Summary of no-eval.", "store 9 no-eval",
            ],
            steps);
        Assert.Equal(new CandidateRun(2, 0, BudgetUsedUp: false), run.Value);
    }

    // SPEC.md §7.6: the stored backtest_json is the evidence JSON of the labelled evidence; no fix until T3.12.
    [Fact]
    public async Task FR08_TheStoredCandidate_HoldsTheLabelledEvidenceJson_AndNoFix()
    {
        Awaiting(4);
        Generates(4, "use-const");

        await Proposer().ProposeAsync(Token);

        var stored = Assert.Single(candidates.Added);
        var labelled = CandidateFakes.Evidence with { CurrentHits = [new CurrentHit("src/b.ts", 7, CandidateFakes.Judge.Label)] };
        Assert.Equal(BacktestEvidenceJson.Serialize(labelled, fixture.Database.Redactor).Value, stored.BacktestJson.Value);
        Assert.Equal((RuleCandidateOrigin.Learned, 4L, "use-const"), (stored.Origin, stored.ClusterId, stored.Rule.RuleId));
        Assert.Null(stored.Rule.Fix);
        Assert.Null(stored.Rule.FixRejectedReason);
    }

    [Fact]
    public async Task FR07_ANotExpressibleCluster_IsCounted_AndTheRunGoesOn()
    {
        Awaiting(4, 9);
        generator.Results[4] = Result<RuleGeneration>.Success(RuleGeneration.NotExpressible);
        Generates(9, "no-eval");

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(new CandidateRun(1, 1, BudgetUsedUp: false), run.Value);
        Assert.Equal(["list", "generate 4", "generate 9", "backtest no-eval", "label Summary of no-eval.", "store 9 no-eval"], steps);
    }

    [Fact]
    public async Task FR07_AClusterWithNoInvalidExample_IsLoggedAndSkipped_AndTheRunGoesOn()
    {
        Awaiting(4, 9);
        generator.Results[4] = Result<RuleGeneration>.Failure(new Error(ErrorCode.NoInvalidExample, "none"));
        Generates(9, "no-eval");

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(new CandidateRun(1, 0, BudgetUsedUp: false), run.Value);
        Assert.Contains(logger.Lines, line => line.Contains("cluster 4", StringComparison.Ordinal) && line.Contains("no invalid example", StringComparison.Ordinal));
    }

    // R-LLM-6: a used-up budget is a clean stop; the candidates already stored are kept and no later cluster runs.
    [Fact]
    public async Task FR07_ABudgetUsedUpDuringGeneration_StopsCleanly_KeepingWhatWasStored()
    {
        Awaiting(4, 9, 12);
        Generates(4, "use-const");
        generator.Results[9] = Result<RuleGeneration>.Failure(new Error(ErrorCode.LlmBudgetUsedUp, "budget"));

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(new CandidateRun(1, 0, BudgetUsedUp: true), run.Value);
        Assert.Equal("generate 9", steps[^1]);
        Assert.Single(candidates.Added);
    }

    [Theory]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.LlmRequestFailed)]
    [InlineData(ErrorCode.DatabaseBusy)]
    [InlineData(ErrorCode.CheckEngineFailed)]
    [InlineData(ErrorCode.TransitionNotAllowed)]
    public async Task FR07_AnyOtherGenerationFailure_StopsTheRun(ErrorCode code)
    {
        Awaiting(4, 9);
        generator.Results[4] = Result<RuleGeneration>.Failure(new Error(code, "failed"));

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(code, run.Error.Code);
        Assert.Equal(["list", "generate 4"], steps);
    }

    // Review of T3.7: a failure that stops the chain is logged with the cluster it stopped at, so a user can find the
    // cluster that blocks later runs, and with the number of candidates already stored (kept, P3-7 (b)).
    [Fact]
    public async Task FR07_AFailureThatStopsTheRun_IsLoggedWithTheClusterId_AndTheCandidatesAlreadyStored()
    {
        Awaiting(4, 9);
        Generates(4, "use-const");
        generator.Results[9] = Result<RuleGeneration>.Failure(new Error(ErrorCode.Timeout, "the request timed out"));

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(ErrorCode.Timeout, run.Error.Code);
        Assert.Contains(
            logger.Lines,
            line => line.Contains("cluster 9", StringComparison.Ordinal)
                && line.Contains("the request timed out", StringComparison.Ordinal)
                && line.Contains("1 candidate(s) stored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR08_ABacktestFailure_IsLoggedWithTheClusterId()
    {
        Awaiting(4);
        Generates(4, "use-const");
        backtester.Result = Result<BacktestEvidence>.Failure(new Error(ErrorCode.GitFailed, "git failed"));

        await Proposer().ProposeAsync(Token);

        Assert.Contains(
            logger.Lines,
            line => line.Contains("cluster 4", StringComparison.Ordinal)
                && line.Contains("git failed", StringComparison.Ordinal)
                && line.Contains("0 candidate(s) stored", StringComparison.Ordinal));
    }

    // A used-up budget is a clean stop, not a failure: it is not logged as one.
    [Fact]
    public async Task FR07_ABudgetStop_IsNotLoggedAsAFailure()
    {
        Awaiting(4);
        generator.Results[4] = Result<RuleGeneration>.Failure(new Error(ErrorCode.LlmBudgetUsedUp, "budget"));

        await Proposer().ProposeAsync(Token);

        Assert.DoesNotContain(logger.Lines, line => line.Contains("stopped at cluster", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR08_ABacktestFailure_StopsTheRun_AndStoresNothing()
    {
        Awaiting(4);
        Generates(4, "use-const");
        backtester.Result = Result<BacktestEvidence>.Failure(new Error(ErrorCode.GitFailed, "git"));

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(ErrorCode.GitFailed, run.Error.Code);
        Assert.Empty(candidates.Added);
        Assert.Equal("backtest use-const", steps[^1]);
    }

    [Fact]
    public async Task FR08_ALabellingFailure_StopsTheRun_AndStoresNothing()
    {
        Awaiting(4);
        Generates(4, "use-const");
        judge.Failure = new Error(ErrorCode.LlmRequestFailed, "failed");

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, run.Error.Code);
        Assert.Empty(candidates.Added);
    }

    [Fact]
    public async Task FR07_AStoreFailure_StopsTheRun()
    {
        Awaiting(4, 9);
        Generates(4, "use-const");
        candidates.AddResult = Result<long?>.Failure(new Error(ErrorCode.DatabaseBusy, "busy"));

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(ErrorCode.DatabaseBusy, run.Error.Code);
        Assert.DoesNotContain("generate 9", steps);
    }

    // DECISIONS P3-7, agent's choice: a cluster the store no longer takes (it returns null) is logged and skipped.
    [Fact]
    public async Task FR07_ACandidateTheStoreDoesNotAdd_IsLoggedAndNotCounted()
    {
        Awaiting(4);
        Generates(4, "use-const");
        candidates.AddResult = Result<long?>.Success(null);

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(new CandidateRun(0, 0, BudgetUsedUp: false), run.Value);
        Assert.Contains(logger.Lines, line => line.Contains("cluster 4", StringComparison.Ordinal) && line.Contains("not stored", StringComparison.Ordinal));
    }

    // DECISIONS P3-7 (c): an id used by a rule file (also one that does not load) or by a proposed candidate gets the first
    // free suffix; the backtest and the stored candidate use it.
    [Fact]
    public async Task FR07_ARuleIdInUse_GetsTheFirstFreeSuffix()
    {
        Awaiting(4);
        Generates(4, "use-const");
        ruleFiles.Set = Result<RuleFileSet>.Success(new RuleFileSet([], [new RuleFileFailure("use-const", new Error(ErrorCode.ConfigInvalid, "bad"))]));
        candidates.Proposed.Add(CandidateFakes.StoredProposed(1, "use-const-2"));

        await Proposer().ProposeAsync(Token);

        Assert.Contains("backtest use-const-3", steps);
        Assert.Equal("use-const-3", Assert.Single(candidates.Added).Rule.RuleId);
        Assert.Contains(logger.Lines, line => line.Contains("use-const-3", StringComparison.Ordinal));
    }

    // DECISIONS P3-7 (c): an id used by a rule file that loads gets a suffix too.
    [Fact]
    public async Task FR07_ARuleIdOfALoadedRuleFile_GetsASuffix()
    {
        Awaiting(4);
        Generates(4, "use-const");
        var loaded = new RuleFile(
            "use-const", "s", "r", RuleMode.Warn, [], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 11),
            CandidateFakes.Rule(fixture.Database.Redactor, "use-const").Check, null, "m");
        ruleFiles.Set = Result<RuleFileSet>.Success(new RuleFileSet([loaded], []));

        await Proposer().ProposeAsync(Token);

        Assert.Equal("use-const-2", Assert.Single(candidates.Added).Rule.RuleId);
    }

    // Two clusters of one run that generate the same id: the second sees the first's stored candidate.
    [Fact]
    public async Task FR07_TwoClustersWithTheSameId_GetDistinctIds()
    {
        Awaiting(4, 9);
        Generates(4, "use-const");
        Generates(9, "use-const");

        await Proposer().ProposeAsync(Token);

        Assert.Equal(["use-const", "use-const-2"], candidates.Added.Select(candidate => candidate.Rule.RuleId));
    }

    [Fact]
    public async Task FR07_AFailureOfTheRulesFolder_StopsTheRun()
    {
        Awaiting(4);
        Generates(4, "use-const");
        ruleFiles.Set = Result<RuleFileSet>.Failure(new Error(ErrorCode.ConfigInvalid, "The rules folder is a link."));

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(ErrorCode.ConfigInvalid, run.Error.Code);
        Assert.DoesNotContain(steps, step => step.StartsWith("backtest", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR07_AFailureToListTheClusters_StopsTheRun()
    {
        clusters.Awaiting = Result<IReadOnlyList<Cluster>>.Failure(new Error(ErrorCode.DatabaseBusy, "busy"));

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(ErrorCode.DatabaseBusy, run.Error.Code);
    }

    // DECISIONS P3-7 (f): the lease is renewed before each cluster's backtest.
    [Fact]
    public async Task TheLease_IsRenewedBeforeEachBacktest()
    {
        Awaiting(4);
        Generates(4, "use-const");
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(7);
        string? during = null;
        backtester.OnRun = async () => during = await fixture.RowAsync();

        await Proposer().ProposeAsync(Token);

        Assert.Equal($"{lease.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + TimeSpan.FromMinutes(22))}", during);
    }

    [Fact]
    public async Task ALostLease_StopsTheRun_BeforeTheBacktest()
    {
        Awaiting(4);
        Generates(4, "use-const");
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(15);
        await fixture.NewLease().TakeAsync(Token);

        var run = await Proposer().ProposeAsync(Token);

        Assert.Equal(ErrorCode.LeaseLost, run.Error.Code);
        Assert.DoesNotContain(steps, step => step.StartsWith("backtest", StringComparison.Ordinal));
    }

    private void Awaiting(params long[] ids) =>
        clusters.Awaiting = Result<IReadOnlyList<Cluster>>.Success([.. ids.Select(CandidateFakes.Proposed)]);

    private void Generates(long clusterId, string ruleId) =>
        generator.Results[clusterId] = Result<RuleGeneration>.Success(new RuleGeneration(CandidateFakes.Rule(fixture.Database.Redactor, ruleId)));

    private CandidateProposer Proposer() =>
        new(clusters, generator, backtester, judge, candidates, ruleFiles, lease, fixture.Database.Redactor, logger);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class RecordingLogger : ILogger<CandidateProposer>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
