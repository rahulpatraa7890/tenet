using Tenet.Agent.Review;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Review;

// SPEC.md §7.12 step 2 and DECISIONS W4-f T4.10-4, T4.10-5, T4.10-r2: writing a demotion goes through the shared mode
// change of tenet rule mode (here the real RuleModeChange over fakes) as Tenet; it saves the lower mode into the rule file,
// never a higher one (R-SEC-7), deletes the demotion and rebuilds the index and AGENTS.md block; a rule file that does not
// load or cannot be written keeps the demotion; clearing only deletes it.
public sealed class RuleHealthReviewTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);

    private readonly ReviewFakes fakes = new();
    private readonly FakeDemotions demotions = new();
    private readonly SavingRules rules = new();
    private readonly FakeHealth health = new();

    private RuleHealthReview Review => new(health, demotions, rules, ModeChange ?? RealModeChange());

    private IRuleModeChange? ModeChange { get; set; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR17_List_EvaluatesEveryLoadedRuleWithItsFileMode_ThenListsWithTheRuleFile()
    {
        var rule = ReviewFakes.ExistingRule("no-db") with { Mode = RuleMode.Block };
        rules.Files.Add(rule);
        var report = new RuleHealthReport("no-db", null, new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, At), false);
        var orphan = new RuleHealthReport("gone", null, new RuleLocalDemotion("gone", RuleMode.Shadow, 0.5, 10, At), false);
        health.Reports.AddRange([orphan, report]);

        var listed = await Review.ListAsync(Token);

        Assert.Equal([new RuleHealthListing(orphan, null), new RuleHealthListing(report, rule)], listed.Value);
        Assert.Equal(RuleMode.Block, Assert.Single(health.Evaluated!));
    }

    [Fact]
    public async Task FR17_Write_SavesTheDemotedMode_ClearsTheDemotion_AndRefreshes()
    {
        rules.Files.Add(ReviewFakes.ExistingRule("no-db") with { Mode = RuleMode.Block });
        demotions.Stored.Add(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, At));

        var outcome = await Review.WriteAsync("no-db", Token);

        Assert.Equal("no-db mode set to warn in .tenet/rules/no-db.yml.", outcome.Value.Message);
        Assert.Contains("the local demotion of no-db was cleared: the mode in its rule file applies again.", outcome.Value.Notes);
        Assert.Equal(RuleMode.Warn, Assert.Single(rules.Saved).Mode);
        Assert.Empty(demotions.Stored);
        Assert.Single(fakes.Index.Replaced);
    }

    // A rule file lowered after the demotion is never raised back to the demotion's mode (R-SEC-7).
    [Fact]
    public async Task FR17_Write_NeverRaisesTheRuleFile()
    {
        rules.Files.Add(ReviewFakes.ExistingRule("no-db") with { Mode = RuleMode.Shadow });
        demotions.Stored.Add(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, At));

        var outcome = await Review.WriteAsync("no-db", Token);

        Assert.Equal("no-db is already shadow in .tenet/rules/no-db.yml; its local demotion is cleared.", outcome.Value.Message);
        Assert.Empty(rules.Saved);
        Assert.Empty(demotions.Stored);
    }

    [Fact]
    public async Task FR17_Write_ARuleAlreadyInMode_WhoseDemotionCannotBeCleared_IsTheFailure()
    {
        rules.Files.Add(ReviewFakes.ExistingRule("no-db") with { Mode = RuleMode.Shadow });
        demotions.Stored.Add(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, At));
        demotions.ClearFailure = new Error(ErrorCode.DatabaseBusy, "locked");

        var outcome = await Review.WriteAsync("no-db", Token);

        Assert.Equal(ErrorCode.DatabaseBusy, outcome.Error.Code);
        Assert.Empty(rules.Saved);
        Assert.Single(demotions.Stored);
    }

    [Fact]
    public async Task FR17_Write_ARuleFileThatDoesNotLoad_KeepsTheDemotion()
    {
        demotions.Stored.Add(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, At));

        var outcome = await Review.WriteAsync("no-db", Token);

        Assert.StartsWith(".tenet/rules/no-db.yml does not load, so nothing was written", outcome.Value.Message, StringComparison.Ordinal);
        Assert.Single(demotions.Stored);
    }

    [Fact]
    public async Task FR17_Write_ARuleFileThatCannotBeWritten_KeepsTheDemotion()
    {
        rules.Files.Add(ReviewFakes.ExistingRule("no-db") with { Mode = RuleMode.Block });
        rules.SaveFailure = new Error(ErrorCode.FileNotEditable, "it is read-only.");
        demotions.Stored.Add(new RuleLocalDemotion("no-db", RuleMode.Warn, 0.5, 10, At));

        var outcome = await Review.WriteAsync("no-db", Token);

        Assert.Equal(".tenet/rules/no-db.yml was not written: it is read-only. The local demotion stays.", outcome.Value.Message);
        Assert.Single(demotions.Stored);
    }

    [Fact]
    public async Task FR17_WriteOrClear_WithoutADemotion_SaysSo()
    {
        rules.Files.Add(ReviewFakes.ExistingRule("no-db"));

        Assert.Equal("no-db has no local demotion to write.", (await Review.WriteAsync("no-db", Token)).Value.Message);
        Assert.Equal("no-db has no local demotion to clear.", (await Review.ClearAsync("no-db", Token)).Value.Message);
        Assert.Empty(rules.Saved);
    }

    [Fact]
    public async Task FR17_ADatabaseFailure_IsTheResult()
    {
        demotions.Failure = new Error(ErrorCode.DatabaseBusy, "locked");

        Assert.Equal(ErrorCode.DatabaseBusy, (await Review.WriteAsync("no-db", Token)).Error.Code);
        Assert.Equal(ErrorCode.DatabaseBusy, (await Review.ClearAsync("no-db", Token)).Error.Code);
    }

    // DECISIONS T4.9-a6, T4.10-r2: the `w` key moves the mode as Tenet, which may only lower it; the target is the lower of
    // the demotion and the file's mode.
    [Theory]
    [InlineData(RuleMode.Block, RuleMode.Warn, RuleMode.Warn)]
    [InlineData(RuleMode.Block, RuleMode.Shadow, RuleMode.Shadow)]
    [InlineData(RuleMode.Warn, RuleMode.Shadow, RuleMode.Shadow)]
    [InlineData(RuleMode.Shadow, RuleMode.Warn, RuleMode.Shadow)]
    public async Task FR17_Write_SetsTheLowerModeAsTenet(RuleMode fileMode, RuleMode demotedTo, RuleMode expected)
    {
        var recording = new RecordingModeChange();
        ModeChange = recording;
        rules.Files.Add(ReviewFakes.ExistingRule("no-db") with { Mode = fileMode });
        demotions.Stored.Add(new RuleLocalDemotion("no-db", demotedTo, 0.5, 10, At));

        await Review.WriteAsync("no-db", Token);

        Assert.Equal(("no-db", expected, RuleModeActor.Tenet), Assert.Single(recording.Calls));
    }

    private RuleModeChange RealModeChange() => new(
        rules,
        fakes.Agents,
        _ => Task.FromResult(Result<RuleModeStores?>.Success(new RuleModeStores(demotions, fakes.Index))),
        fakes.Redactor);

    private sealed class RecordingModeChange : IRuleModeChange
    {
        public List<(string RuleId, RuleMode Mode, RuleModeActor Actor)> Calls { get; } = [];

        public Task<Result<RuleModeChangeReport>> SetAsync(string ruleId, RuleMode mode, RuleModeActor actor, CancellationToken cancellationToken)
        {
            Calls.Add((ruleId, mode, actor));
            return Task.FromResult(Result<RuleModeChangeReport>.Success(new RuleModeChangeReport(RuleModeChangeOutcome.Changed, [])));
        }
    }

    private sealed class FakeHealth : IRuleHealthService
    {
        public List<RuleHealthReport> Reports { get; } = [];

        public IReadOnlyCollection<RuleMode>? Evaluated { get; private set; }

        public Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateAsync(
            IReadOnlyDictionary<string, RuleMode> fileModes, CancellationToken cancellationToken)
        {
            Evaluated = [.. fileModes.Values];
            return Task.FromResult(Result<IReadOnlyList<RuleDemotionNotice>>.Success([]));
        }

        public Task<Result<IReadOnlyList<RuleHealthReport>>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<RuleHealthReport>>.Success([.. Reports]));
    }

    private sealed class FakeDemotions : IRuleHealthStore
    {
        public List<RuleLocalDemotion> Stored { get; } = [];

        public Error? Failure { get; set; }

        public Error? ClearFailure { get; set; }

        public Task<Result<IReadOnlyList<RuleHealth>>> ListHealthAsync(
            DateTimeOffset now, int windowDays, int minSample, CancellationToken cancellationToken) => throw new InvalidOperationException("not used");

        public Task<Result<IReadOnlyList<RuleLocalDemotion>>> ListDemotionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Failure is { } failure
                ? Result<IReadOnlyList<RuleLocalDemotion>>.Failure(failure)
                : Result<IReadOnlyList<RuleLocalDemotion>>.Success([.. Stored]));

        public Task<Result<bool>> DemoteAsync(RuleLocalDemotion demotion, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the review never demotes");

        public Task<Result<bool>> ClearDemotionAsync(string ruleId, CancellationToken cancellationToken) =>
            ClearFailure is { } clearFailure ? Task.FromResult(Result<bool>.Failure(clearFailure)) :
            Task.FromResult(Failure is { } failure
                ? Result<bool>.Failure(failure)
                : Result<bool>.Success(Stored.RemoveAll(demotion => demotion.RuleId == ruleId) > 0));
    }

    private sealed class SavingRules : IRuleFileStore
    {
        public List<RuleFile> Files { get; } = [];

        public List<RuleFile> Saved { get; } = [];

        public Error? SaveFailure { get; set; }

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<RuleFileSet>.Success(new RuleFileSet([.. Files], [])));

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken)
        {
            if (SaveFailure is { } failure)
            {
                return Task.FromResult(Result.Failure(failure));
            }

            Saved.Add(rule);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => throw new InvalidOperationException("not used");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used");

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used");
    }
}
