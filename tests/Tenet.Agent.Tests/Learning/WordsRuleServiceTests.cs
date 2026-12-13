using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Agent.Learning;
using Tenet.Agent.Tests.Llm;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §7.17 and DECISIONS P3-11: a rule from words takes the learn lease, asks C6 for examples, waits for the
// developer's confirmation, generates and validates the check, backtests it (C5 labels the hits) and stores a candidate
// with origin words. Nothing is stored before the confirmation; a cancel, a used-up budget or no rule store nothing.
// The steps are fakes; the lease and the candidate store are real.
public sealed class WordsRuleServiceTests : IAsyncLifetime
{
    private const int MaxLines = 5;

    private readonly List<string> steps = [];

    private LeaseFixture fixture = null!;
    private SqliteRuleCandidateStore candidates = null!;
    private FakeWriter writer = null!;
    private FakeConfirmation confirmation = null!;
    private FakeGenerator generator = null!;
    private FakeBacktester backtester = null!;
    private FakeJudge judge = null!;

    public async ValueTask InitializeAsync()
    {
        fixture = await LeaseFixture.CreateAsync();
        candidates = new SqliteRuleCandidateStore(fixture.Database.Connections);
        writer = new FakeWriter(steps, Proposed());
        confirmation = new FakeConfirmation(steps);
        generator = new FakeGenerator(steps, Rule());
        backtester = new FakeBacktester(steps);
        judge = new FakeJudge(steps);
    }

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    // SPEC.md §7.17 steps 2 to 5: C6, confirmation, generation, backtest and C5 run in that order, and the candidate is
    // stored with origin words, its confirmed examples and the labelled evidence; the lease is released at the end.
    [Fact]
    public async Task FR22_AConfirmedRule_IsStoredWithOriginWords_ItsExamples_AndTheLabelledBacktest()
    {
        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal(["write", "confirm", "generate", "backtest", "label"], steps);
        Assert.Equal((WordsRuleOutcome.Stored, true, "db-via-repository"), (run.Outcome, run.TookLease, run.RuleId));
        var stored = (await candidates.GetAsync(run.CandidateId!.Value, Token)).Value!;
        Assert.Equal((RuleCandidateOrigin.Words, RuleCandidateStatus.Proposed, (long?)null), (stored.Origin, stored.Status, stored.ClusterId));
        Assert.Equal(
            [
                new CandidateExample(CandidateExampleKind.Invalid, "db.query(1);", CandidateExampleSource.Developer),
                new CandidateExample(CandidateExampleKind.Valid, "orders.list();", CandidateExampleSource.Llm),
            ],
            stored.Examples);
        Assert.Contains("\"likely_real\":true", stored.BacktestJson, StringComparison.Ordinal);
        Assert.Equal("Route files must not call the database directly.", judge.Summary);
        Assert.Null(await fixture.RowAsync());
    }

    // SPEC.md §7.17 step 3, §10 FR-22: no candidate is stored before the confirmation, and the lease is held meanwhile.
    [Fact]
    public async Task FR22_NothingIsStored_BeforeTheConfirmation()
    {
        long? before = null;
        string? lease = null;
        confirmation.OnConfirm = async () =>
        {
            before = (await candidates.ListProposedAsync(Token)).Value.Count;
            lease = await fixture.RowAsync();
        };

        await Service().RunAsync(Request(), Token);

        Assert.Equal(0, before);
        Assert.NotNull(lease);
    }

    // DECISIONS P3-11 (b): a cancel stores nothing and generates nothing.
    [Fact]
    public async Task FR22_ACancel_StoresNothing()
    {
        confirmation.Answer = _ => null;

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal(WordsRuleOutcome.Cancelled, run.Outcome);
        Assert.Equal(["write", "confirm"], steps);
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
        Assert.Null(await fixture.RowAsync());
    }

    // DECISIONS P3-11 (i): the confirmed examples, as the developer edited them, are the ones generated from and stored.
    [Fact]
    public async Task FR22_TheEditedExamples_AreGeneratedFrom_AndStored()
    {
        var edited = Proposed() with
        {
            Examples =
            [
                new NewCandidateExample(CandidateExampleKind.Invalid, Redact("db.exec(9);"), CandidateExampleSource.Developer),
                new NewCandidateExample(CandidateExampleKind.Valid, Redact("orders.list();"), CandidateExampleSource.Llm),
            ],
        };
        confirmation.Answer = _ => edited;

        var run = await Service().RunAsync(Request(), Token);

        Assert.Same(edited, generator.Confirmed);
        var stored = (await candidates.GetAsync(run.CandidateId!.Value, Token)).Value!;
        Assert.Equal(("db.exec(9);", CandidateExampleSource.Developer), (stored.Examples[0].Code, stored.Examples[0].Source));
    }

    public static TheoryData<string> BrokenConfirmations() => new() { "no-valid", "no-invalid", "too-long", "blank" };

    // DECISIONS P3-11 (p): a confirmation without an invalid or a valid example, or with an example over its limits,
    // is refused; nothing is generated or stored.
    [Theory]
    [MemberData(nameof(BrokenConfirmations))]
    public async Task FR22_ABrokenConfirmation_IsRefused_AndNothingIsGenerated(string broken)
    {
        var proposed = Proposed();
        var examples = broken switch
        {
            "no-valid" => proposed.Examples.Where(example => example.Kind == CandidateExampleKind.Invalid).ToArray(),
            "no-invalid" => proposed.Examples.Where(example => example.Kind == CandidateExampleKind.Valid).ToArray(),
            "too-long" => [.. proposed.Examples, new NewCandidateExample(CandidateExampleKind.Valid, Redact("1\n2\n3\n4\n5\n6"), CandidateExampleSource.Developer)],
            _ => [.. proposed.Examples, new NewCandidateExample(CandidateExampleKind.Valid, Redact(" \n "), CandidateExampleSource.Developer)],
        };
        confirmation.Answer = _ => proposed with { Examples = examples };

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.ExampleInvalid), (run.Outcome, run.Failure?.Code));
        Assert.Equal(["write", "confirm"], steps);
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
    }

    public static TheoryData<string, string[]> BrokenScopes() => new()
    {
        { "cobol", ["src/routes/**/*.ts"] },
        { "typescript", ["/etc/passwd"] },
        { "typescript", ["../x.ts"] },
        { "typescript", [] },
    };

    // DECISIONS P3-11 (t): the confirmed language and globs are checked again as for C6's output; a confirmation that
    // fails is refused before any generation (so before any C3 call), and nothing is stored.
    [Theory]
    [MemberData(nameof(BrokenScopes))]
    public async Task FR22_AConfirmedLanguageOrGlobThatIsNotValid_IsRefused_BeforeGeneration(string language, string[] globs)
    {
        confirmation.Answer = proposed => proposed with { Language = language, Files = [.. globs.Select(Redact)] };

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.ExampleInvalid), (run.Outcome, run.Failure?.Code));
        Assert.Equal(["write", "confirm"], steps);
        Assert.Null(generator.Confirmed);
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
        Assert.Null(await fixture.RowAsync());
    }

    // SPEC.md §7.17, DECISIONS P3-11 (m): no rule after the last attempt is a result with its reason; nothing stored.
    [Fact]
    public async Task FR22_NoRule_IsReportedWithTheReason_AndNothingIsStored()
    {
        generator.Answer = Result<WordsRuleGeneration>.Success(new WordsRuleGeneration(null, "The rule does not match invalid_1, code it must match."));

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.NotExpressible, "The rule does not match invalid_1, code it must match."), (run.Outcome, run.Reason));
        Assert.Equal(["write", "confirm", "generate"], steps);
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
    }

    // DECISIONS P3-11 (c), R-LLM-6: a used-up budget at C6 or in generation is a clean stop; nothing stored.
    [Fact]
    public async Task FR22_AUsedUpBudget_IsACleanStop_AtC6_AndInGeneration()
    {
        writer.Answer = Result<WordsExamples>.Failure(new Error(ErrorCode.LlmBudgetUsedUp, "used up"));
        var atC6 = await Service().RunAsync(Request(), Token);

        writer.Answer = Result<WordsExamples>.Success(Proposed());
        generator.Answer = Result<WordsRuleGeneration>.Failure(new Error(ErrorCode.LlmBudgetUsedUp, "used up"));
        var inGeneration = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.BudgetUsedUp, (Error?)null), (atC6.Outcome, atC6.Failure));
        Assert.Equal((WordsRuleOutcome.BudgetUsedUp, (Error?)null), (inGeneration.Outcome, inGeneration.Failure));
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
    }

    // DECISIONS P3-11 (d): C6's output refused three times is a failure; nothing is confirmed or stored.
    [Fact]
    public async Task FR22_C6Refused_IsAFailure()
    {
        writer.Answer = Result<WordsExamples>.Failure(new Error(ErrorCode.LlmRefused, "refused"));

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.LlmRefused), (run.Outcome, run.Failure?.Code));
        Assert.Equal(["write"], steps);
    }

    // DECISIONS P3-11 (c): a live lease held by another run: nothing runs.
    [Fact]
    public async Task FR22_ALiveLeaseHeldByAnotherRun_RunsNothing()
    {
        await fixture.PlantOtherAsync(AgentTestDatabase.Now.AddMinutes(5));

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.AlreadyRunning, false), (run.Outcome, run.TookLease));
        Assert.Empty(steps);
    }

    // DECISIONS P3-11 (g): a rule id held by another proposed candidate is a failure; nothing new is stored.
    [Fact]
    public async Task FR22_ARuleIdInUse_IsAFailure()
    {
        Assert.True((await Service().RunAsync(Request(), Token)).Outcome == WordsRuleOutcome.Stored);

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.RuleIdInUse), (run.Outcome, run.Failure?.Code));
        Assert.Single((await candidates.ListProposedAsync(Token)).Value);
    }

    // SPEC.md §7.6: a backtest failure stops the run; nothing is stored.
    [Fact]
    public async Task FR22_ABacktestFailure_StoresNothing()
    {
        backtester.Answer = Result<BacktestEvidence>.Failure(new Error(ErrorCode.GitFailed, "git failed"));

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.GitFailed), (run.Outcome, run.Failure?.Code));
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
        Assert.Null(await fixture.RowAsync());
    }

    // SPEC.md §7.17 step 3: a confirmation that fails stops the run; nothing is generated or stored; the lease is released.
    [Fact]
    public async Task FR22_AConfirmationFailure_StopsTheRun_AndStoresNothing()
    {
        confirmation.Failure = new Error(ErrorCode.ProcessStartFailed, "the dialogue could not start");

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.ProcessStartFailed), (run.Outcome, run.Failure?.Code));
        Assert.Equal(["write", "confirm"], steps);
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
        Assert.Null(await fixture.RowAsync());
    }

    // SPEC.md §7.6: a C5 labelling failure (here a timeout) stops the run; nothing is stored.
    [Fact]
    public async Task FR22_ALabellingFailure_StoresNothing()
    {
        judge.Failure = new Error(ErrorCode.Timeout, "timed out");

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.Timeout), (run.Outcome, run.Failure?.Code));
        Assert.Equal(["write", "confirm", "generate", "backtest", "label"], steps);
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
    }

    // DECISIONS P3-11 (c), R-LLM-6: a budget used up at the backtest or at the labels is a clean stop; nothing stored.
    [Theory]
    [InlineData("backtest")]
    [InlineData("label")]
    public async Task FR22_AUsedUpBudget_AtTheBacktestOrTheLabels_IsACleanStop(string step)
    {
        var usedUp = new Error(ErrorCode.LlmBudgetUsedUp, "used up");
        if (step == "backtest")
        {
            backtester.Answer = Result<BacktestEvidence>.Failure(usedUp);
        }
        else
        {
            judge.Failure = usedUp;
        }

        var run = await Service().RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.BudgetUsedUp, (Error?)null, true), (run.Outcome, run.Failure, run.TookLease));
        Assert.Empty((await candidates.ListProposedAsync(Token)).Value);
    }

    // A lease that cannot be taken (here a busy database) is a failure; nothing runs and no lease was taken.
    [Fact]
    public async Task FR22_ALeaseThatCannotBeTaken_IsAFailure_AndRunsNothing()
    {
        var store = new FailingLeaseStore(fixture.Store) { TakeFailure = new Error(ErrorCode.DatabaseBusy, "busy") };

        var run = await Service(LearnLease.Create(store, fixture.Clock)).RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Failed, ErrorCode.DatabaseBusy, false), (run.Outcome, run.Failure?.Code, run.TookLease));
        Assert.Empty(steps);
    }

    // A lease that cannot be deleted expires on its own: the run's own outcome stands.
    [Fact]
    public async Task FR22_ALeaseThatCannotBeReleased_KeepsTheRunsOutcome()
    {
        var store = new FailingLeaseStore(fixture.Store) { ReleaseFailure = new Error(ErrorCode.DatabaseBusy, "busy") };

        var run = await Service(LearnLease.Create(store, fixture.Clock)).RunAsync(Request(), Token);

        Assert.Equal((WordsRuleOutcome.Stored, (Error?)null), (run.Outcome, run.Failure));
        Assert.Equal(1, store.Releases);
    }

    // The lease is released however the steps end, also when one throws or the run is cancelled.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR22_AThrowingOrCancelledStep_StillReleasesTheLease(bool cancelled)
    {
        writer.Thrown = cancelled ? new OperationCanceledException() : new InvalidOperationException("boom");

        await Assert.ThrowsAnyAsync<Exception>(() => Service().RunAsync(Request(), Token));

        Assert.Null(await fixture.RowAsync());
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Redacted<string> Redact(string text) => fixture.Database.Redactor.Redact(text);

    private WordsRuleRequest Request() => new(Redact("Route files must not call the database directly."), Redact("db.query(1);"), null);

    private WordsExamples Proposed() => new(
        "typescript",
        [Redact("src/routes/**/*.ts")],
        [
            new NewCandidateExample(CandidateExampleKind.Invalid, Redact("db.query(1);"), CandidateExampleSource.Developer),
            new NewCandidateExample(CandidateExampleKind.Valid, Redact("orders.list();"), CandidateExampleSource.Llm),
        ]);

    private GeneratedRule Rule()
    {
        using var document = JsonDocument.Parse("""{"pattern":"db.query"}""");
        return new GeneratedRule(
            new NewCandidateRule(
                "db-via-repository",
                Redact("Route files must not call the database directly."),
                Redact("Keeps queries in one place."),
                "typescript",
                [Redact("src/routes/**/*.ts")],
                Redact("""{"pattern":"db.query"}"""),
                null,
                null,
                Redact("Move the call into a repository.")),
            new RuleCheck("db-via-repository", "typescript", ["src/routes/**/*.ts"], document.RootElement.Clone()));
    }

    private WordsRuleService Service(LearnLease? lease = null) => new(
        lease ?? fixture.NewLease(),
        writer,
        confirmation,
        generator,
        backtester,
        judge,
        candidates,
        fixture.Database.Redactor,
        new CandidateRuleParser(),
        new LlmUsageTally(fixture.Database.Usage),
        NullLogger<WordsRuleService>.Instance,
        MaxLines);

    private sealed class FakeWriter(List<string> steps, WordsExamples proposed) : IRuleExampleWriter
    {
        public Result<WordsExamples> Answer { get; set; } = Result<WordsExamples>.Success(proposed);

        public Exception? Thrown { get; set; }

        public Task<Result<WordsExamples>> WriteAsync(WordsRuleRequest request, CancellationToken cancellationToken)
        {
            steps.Add("write");
            return Thrown is { } thrown ? throw thrown : Task.FromResult(Answer);
        }
    }

    private sealed class FakeConfirmation(List<string> steps) : IExampleConfirmation
    {
        public Func<WordsExamples, WordsExamples?> Answer { get; set; } = proposed => proposed;

        public Func<Task>? OnConfirm { get; set; }

        public Error? Failure { get; set; }

        public async Task<Result<WordsExamples?>> ConfirmAsync(Redacted<string> statement, WordsExamples proposed, CancellationToken cancellationToken)
        {
            steps.Add("confirm");
            if (OnConfirm is { } run)
            {
                await run();
            }

            return Failure is { } failure ? Result<WordsExamples?>.Failure(failure) : Result<WordsExamples?>.Success(Answer(proposed));
        }
    }

    private sealed class FakeGenerator(List<string> steps, GeneratedRule rule) : IWordsRuleGenerator
    {
        public Result<WordsRuleGeneration> Answer { get; set; } = Result<WordsRuleGeneration>.Success(new WordsRuleGeneration(rule, null));

        public WordsExamples? Confirmed { get; private set; }

        public Task<Result<WordsRuleGeneration>> GenerateAsync(Redacted<string> statement, WordsExamples confirmed, CancellationToken cancellationToken)
        {
            steps.Add("generate");
            Confirmed = confirmed;
            return Task.FromResult(Answer);
        }
    }

    private sealed class FakeBacktester(List<string> steps) : IBacktester
    {
        public Result<BacktestEvidence> Answer { get; set; } = Result<BacktestEvidence>.Success(BacktestEvidence.Create(
            new BacktestWindow(3, 200, false, 0, 0), [], [new CurrentHit("src/routes/a.ts", 4, null)]));

        public Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken)
        {
            steps.Add("backtest");
            return Task.FromResult(Answer);
        }
    }

    private sealed class FakeJudge(List<string> steps) : IBacktestJudge
    {
        public string? Summary { get; private set; }

        public Error? Failure { get; set; }

        public Task<Result<BacktestEvidence>> LabelAsync(BacktestEvidence evidence, string summary, CancellationToken cancellationToken)
        {
            steps.Add("label");
            Summary = summary;
            return Task.FromResult(Failure is { } failure
                ? Result<BacktestEvidence>.Failure(failure)
                : Result<BacktestEvidence>.Success(evidence with
                {
                    CurrentHits = [.. evidence.CurrentHits.Select(hit => hit with { Label = new HitLabel(true, "real") })],
                }));
        }
    }

    // The real lease store, with a take or a release that can be made to fail.
    private sealed class FailingLeaseStore(ILeaseStore inner) : ILeaseStore
    {
        public Error? TakeFailure { get; init; }

        public Error? ReleaseFailure { get; init; }

        public int Releases { get; private set; }

        public Task<Result<bool>> TakeAsync(string name, string holder, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
            TakeFailure is { } failure
                ? Task.FromResult(Result<bool>.Failure(failure))
                : inner.TakeAsync(name, holder, now, expiresAt, cancellationToken);

        public Task<Result<bool>> RenewAsync(string name, string holder, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
            inner.RenewAsync(name, holder, expiresAt, cancellationToken);

        public Task<Result<bool>> ReleaseAsync(string name, string holder, CancellationToken cancellationToken)
        {
            Releases++;
            return ReleaseFailure is { } failure
                ? Task.FromResult(Result<bool>.Failure(failure))
                : inner.ReleaseAsync(name, holder, cancellationToken);
        }
    }
}
