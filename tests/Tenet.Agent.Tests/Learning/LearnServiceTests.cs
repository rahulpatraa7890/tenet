using Microsoft.Extensions.Logging;
using Tenet.Agent.Learning;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Corrections;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §9 "Run order and output" and "One learn at a time" (DECISIONS P2-22, P2-23, P2-31, P2-32 (c), (f)): learn
// takes the lease, then runs the silent detector, the chat detector and clustering, in that order; a used-up budget
// stops it cleanly, any other failure stops it; refused corrections let clustering finish; the lease is deleted at the
// end. The steps are fakes that record their order; the lease is real.
public sealed class LearnServiceTests : IAsyncLifetime
{
    private readonly List<string> steps = [];
    private readonly RecordingLogger logger = new();

    private LeaseFixture fixture = null!;
    private FakeDetector silent = null!;
    private FakeDetector chat = null!;
    private FakeClusterer clusterer = null!;
    private LlmUsageTally tally = null!;

    public async ValueTask InitializeAsync()
    {
        fixture = await LeaseFixture.CreateAsync();
        silent = new FakeDetector("silent", steps);
        chat = new FakeDetector("chat", steps);
        clusterer = new FakeClusterer(steps);
        tally = new LlmUsageTally(fixture.Database.Usage);
    }

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR06_Learn_RunsSilent_ThenChat_ThenClustering_AndReleasesTheLease()
    {
        silent.Found = 2;
        chat.Found = 1;
        clusterer.Run = Result<ClusteringRun>.Success(new ClusteringRun(3, 1, 0, BudgetUsedUp: false));

        var run = await Service().RunAsync(Token);

        Assert.Equal(["silent", "chat", "cluster"], steps);
        Assert.Equal(new LearnRun(LearnOutcome.Done, TookLease: true, 2, 1, 3, 1, 0, null, new LlmUsageTotals(0, 0, LlmTokenCounts.None)), run);
        Assert.Null(await fixture.RowAsync());
    }

    [Fact]
    public async Task Learn_HoldsTheLease_WhileItsStepsRun()
    {
        string? during = null;
        silent.OnRun = async () => during = await fixture.RowAsync();

        await Service().RunAsync(Token);

        Assert.NotNull(during);
    }

    [Fact]
    public async Task Learn_WhileAnotherRunHoldsALiveLease_RunsNothing_LogsIt_AndKeepsTheirLease()
    {
        await fixture.PlantOtherAsync(AgentTestDatabase.Now + TimeSpan.FromMinutes(5));

        var run = await Service().RunAsync(Token);

        Assert.Equal((LearnOutcome.AlreadyRunning, false), (run.Outcome, run.TookLease));
        Assert.Empty(steps);
        Assert.StartsWith(LeaseFixture.OtherHolder, await fixture.RowAsync(), StringComparison.Ordinal);
        Assert.Contains(logger.Lines, line => line.Contains("already running", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Learn_WithAStaleLease_TakesItOver_AndRuns()
    {
        await fixture.PlantOtherAsync(AgentTestDatabase.Now - TimeSpan.FromMinutes(1));

        var run = await Service().RunAsync(Token);

        Assert.Equal(LearnOutcome.Done, run.Outcome);
        Assert.Equal(["silent", "chat", "cluster"], steps);
    }

    [Fact]
    public async Task Learn_WhenTheDatabaseIsLockedForTheLease_FailsWithDatabaseBusy_AndRunsNothing()
    {
        var locked = new FakeLeaseStore(Result<bool>.Failure(new Error(ErrorCode.DatabaseBusy, "locked")));

        var run = await Service(LearnLease.Create(locked, fixture.Clock)).RunAsync(Token);

        Assert.Equal((LearnOutcome.Failed, false, ErrorCode.DatabaseBusy), (run.Outcome, run.TookLease, run.Failure!.Code));
        Assert.Empty(steps);
    }

    [Fact]
    public async Task Learn_WhenTheChatDetectorUsesUpTheBudget_StopsCleanly_WithoutClustering()
    {
        silent.Found = 1;
        chat.Failure = new Error(ErrorCode.LlmBudgetUsedUp, "budget");

        var run = await Service().RunAsync(Token);

        Assert.Equal(["silent", "chat"], steps);
        Assert.Equal((LearnOutcome.BudgetUsedUp, true, 1, null), (run.Outcome, run.TookLease, run.SilentFound, run.Failure));
        Assert.Null(await fixture.RowAsync());
    }

    [Fact]
    public async Task Learn_WhenClusteringUsesUpTheBudget_StopsCleanly()
    {
        clusterer.Run = Result<ClusteringRun>.Success(new ClusteringRun(1, 0, 0, BudgetUsedUp: true));

        var run = await Service().RunAsync(Token);

        Assert.Equal((LearnOutcome.BudgetUsedUp, 1), (run.Outcome, run.Clustered));
    }

    [Theory]
    [InlineData(ErrorCode.GitFailed)]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.DatabaseBusy)]
    [InlineData(ErrorCode.LeaseLost)]
    public async Task Learn_WhenTheSilentDetectorFails_Stops_AndReportsTheFailure(ErrorCode code)
    {
        silent.Failure = new Error(code, "failed");

        var run = await Service().RunAsync(Token);

        Assert.Equal(["silent"], steps);
        Assert.Equal((LearnOutcome.Failed, true, code), (run.Outcome, run.TookLease, run.Failure!.Code));
        Assert.Contains(logger.Lines, line => line.Contains("stopped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Learn_WhenTheChatDetectorsRequestFails_StopsBeforeClustering()
    {
        chat.Failure = new Error(ErrorCode.LlmRequestFailed, "failed");

        var run = await Service().RunAsync(Token);

        Assert.Equal(["silent", "chat"], steps);
        Assert.Equal(ErrorCode.LlmRequestFailed, run.Failure!.Code);
    }

    [Fact]
    public async Task Learn_WhenClusteringFails_ReportsTheFailure()
    {
        clusterer.Run = Result<ClusteringRun>.Failure(new Error(ErrorCode.Timeout, "slow"));

        var run = await Service().RunAsync(Token);

        Assert.Equal((LearnOutcome.Failed, ErrorCode.Timeout), (run.Outcome, run.Failure!.Code));
    }

    [Fact]
    public async Task Learn_WithRefusedCorrections_FinishesClustering_AndCountsThem()
    {
        clusterer.Run = Result<ClusteringRun>.Success(new ClusteringRun(2, 0, 1, BudgetUsedUp: false));

        var run = await Service().RunAsync(Token);

        Assert.Equal((LearnOutcome.Done, 2, 1), (run.Outcome, run.Clustered, run.Refused));
    }

    [Fact]
    public async Task Learn_LogsItsSummary_AndTheCostLine()
    {
        await tally.AddAsync(new NewLlmUsage("C1", "small-model", new LlmTokenCounts(10, 0, 0, 2), 5, LlmCallOutcome.Valid, false, AgentTestDatabase.Now), Token);

        var run = await Service().RunAsync(Token);

        Assert.Equal(new LlmUsageTotals(1, 0, new LlmTokenCounts(10, 0, 0, 2)), run.Usage);
        Assert.Contains(LearnMessages.CostLine(run.Usage), logger.Lines);
        Assert.Contains(LearnMessages.Summary(run), logger.Lines);
    }

    private LearnService Service(LearnLease? lease = null) =>
        new(lease ?? fixture.NewLease(), silent, chat, clusterer, tally, logger);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeDetector(string name, List<string> steps) : ICorrectionDetector
    {
        public int Found { get; set; }

        public Error? Failure { get; set; }

        public Func<Task>? OnRun { get; set; }

        public async Task<Result<int>> DetectAsync(CancellationToken cancellationToken)
        {
            steps.Add(name);
            if (OnRun is not null)
            {
                await OnRun();
            }

            return Failure is { } failure ? Result<int>.Failure(failure) : Result<int>.Success(Found);
        }
    }

    private sealed class FakeClusterer(List<string> steps) : IClusterer
    {
        public Result<ClusteringRun> Run { get; set; } = Result<ClusteringRun>.Success(new ClusteringRun(0, 0, 0, false));

        public Task<Result<ClusterJoin>> AssignAsync(Correction correction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ClusteringRun>> AssignUnclusteredAsync(CancellationToken cancellationToken)
        {
            steps.Add("cluster");
            return Task.FromResult(Run);
        }
    }

    private sealed class FakeLeaseStore(Result<bool> taken) : ILeaseStore
    {
        public Task<Result<bool>> TakeAsync(string name, string holder, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
            Task.FromResult(taken);

        public Task<Result<bool>> RenewAsync(string name, string holder, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
            Task.FromResult(taken);

        public Task<Result<bool>> ReleaseAsync(string name, string holder, CancellationToken cancellationToken) =>
            Task.FromResult(taken);
    }

    private sealed class RecordingLogger : ILogger<LearnService>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
