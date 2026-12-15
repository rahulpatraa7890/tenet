using System.Text.Json;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Checks.Tests.RuleFiles;

// FR-17, SPEC.md §2, §5.5, §7.12 (DECISIONS W4-d T4.9 (2)-(4)): `tenet rule mode` writes only the mode into the rule file,
// keeping approved_by and approved_at; it clears that rule's local demotion (an explicit developer action, R-SEC-7),
// rebuilds the rules index and updates the AGENTS.md block. The current mode writes nothing. It runs no rule test and no
// check engine, and the rule file is written before the database is touched, so `off` works even when the database does not.
public sealed class RuleModeChangeTests
{
    private const string Id = "no-console";

    private readonly List<string> log = [];
    private readonly FakeRules rules;
    private readonly FakeAgents agents;
    private readonly FakeHealth health;
    private readonly FakeIndex index;

    public RuleModeChangeTests()
    {
        rules = new FakeRules(log, Rule(Id, RuleMode.Warn), Rule("other", RuleMode.Block));
        agents = new FakeAgents(log);
        health = new FakeHealth(log);
        index = new FakeIndex(log);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(RuleMode.Off)]
    [InlineData(RuleMode.Shadow)]
    [InlineData(RuleMode.Block)]
    public async Task FR17_ANewMode_IsWrittenIntoTheRuleFile_AndNothingElseChanges(RuleMode mode)
    {
        var changed = await Change().SetAsync(Id, mode, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.Changed, changed.Value.Outcome);
        var saved = Assert.Single(rules.Saved);
        Assert.Equal(rules.Stored[0] with { Mode = mode }, saved);
        Assert.Equal(("Ann", new DateOnly(2026, 1, 1)), (saved.ApprovedBy, saved.ApprovedAt));
    }

    // Order: the rule file first, then the demotion, the index and the AGENTS.md block.
    [Fact]
    public async Task FR17_TheRuleFileIsWrittenFirst_ThenTheDemotionIsCleared_ThenTheIndexAndTheBlockAreRebuilt()
    {
        health.Demoted = true;

        var changed = await Change().SetAsync(Id, RuleMode.Block, RuleModeActor.Developer, Token);

        Assert.Equal(["load", "save no-console", "clear no-console", "load", "index no-console,other", "agents"], log);
        Assert.Equal([$"the local demotion of {Id} was cleared: the mode in its rule file applies again."], changed.Value.Notes);
        Assert.Equal(RuleMode.Block, index.Entries.Single(entry => entry.Id == Id).Mode);
    }

    [Fact]
    public async Task FR17_WithoutALocalDemotion_NoDemotionNoteIsPrinted()
    {
        var changed = await Change().SetAsync(Id, RuleMode.Block, RuleModeActor.Developer, Token);

        Assert.Empty(changed.Value.Notes);
    }

    // DECISIONS W4-d T4.9 (4): nothing is written, not even the demotion.
    [Fact]
    public async Task FR17_TheCurrentMode_WritesNothing()
    {
        health.Demoted = true;

        var changed = await Change().SetAsync(Id, RuleMode.Warn, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.AlreadyInMode, changed.Value.Outcome);
        Assert.Equal(["load", "demotions"], log);
        Assert.Empty(changed.Value.Notes);
    }

    // DECISIONS T4.9-a2 (iii): the current mode writes nothing, but a demotion that still lowers the rule is said.
    [Fact]
    public async Task FR17_TheCurrentMode_WithALocalDemotionBelowIt_WritesNothing_AndSaysTheDemotionStillApplies()
    {
        health.Demotions.Add(new RuleLocalDemotion(Id, RuleMode.Shadow, 0.5, 20, DateTimeOffset.UnixEpoch));

        var changed = await Change().SetAsync(Id, RuleMode.Warn, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.AlreadyInMode, changed.Value.Outcome);
        Assert.Equal(["a local demotion to shadow still applies; clear it in tenet review."], changed.Value.Notes);
        Assert.Equal(["load", "demotions"], log);
    }

    // A demotion stored before the rule file was lowered does not lower the rule (the lower of the two applies).
    [Fact]
    public async Task FR17_TheCurrentMode_WithADemotionThatDoesNotLowerIt_GivesNoNote()
    {
        health.Demotions.Add(new RuleLocalDemotion(Id, RuleMode.Warn, 0.5, 20, DateTimeOffset.UnixEpoch));
        health.Demotions.Add(new RuleLocalDemotion("other", RuleMode.Shadow, 0.5, 20, DateTimeOffset.UnixEpoch));

        var changed = await Change().SetAsync(Id, RuleMode.Warn, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.AlreadyInMode, changed.Value.Outcome);
        Assert.Empty(changed.Value.Notes);
    }

    [Fact]
    public async Task FR17_TheCurrentMode_WithADatabaseThatCannotBeOpened_SaysTheDemotionWasNotChecked()
    {
        var changed = await Change(open: _ => Task.FromResult(Result<RuleModeStores?>.Failure(new Error(ErrorCode.DatabaseBusy, "the database stayed locked."))))
            .SetAsync(Id, RuleMode.Warn, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.AlreadyInMode, changed.Value.Outcome);
        Assert.Equal(["whether a local demotion still applies could not be checked: the database stayed locked."], changed.Value.Notes);
    }

    [Fact]
    public async Task FR17_TheCurrentMode_WithNoDatabaseYet_GivesNoNote()
    {
        var changed = await Change(open: _ => Task.FromResult(Result<RuleModeStores?>.Success(null))).SetAsync(Id, RuleMode.Warn, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.AlreadyInMode, changed.Value.Outcome);
        Assert.Empty(changed.Value.Notes);
    }

    // R-SEC-7, DECISIONS T4.9-a6: as Tenet (the review's w key) a raise is refused as such, never reported as "already".
    [Theory]
    [InlineData("no-console", RuleMode.Block)]
    [InlineData("other", RuleMode.Block)]
    public async Task FR17_AsTenet_RaisingOrKeepingAMode_IsNotDoneAsAChange(string ruleId, RuleMode mode)
    {
        var changed = await Change().SetAsync(ruleId, mode, RuleModeActor.Tenet, Token);

        Assert.Empty(rules.Saved);
        Assert.Equal(ruleId == Id ? RuleModeChangeOutcome.NotAllowed : RuleModeChangeOutcome.AlreadyInMode, changed.Value.Outcome);
    }

    [Fact]
    public async Task FR17_AsTenet_LoweringAMode_IsWritten()
    {
        var changed = await Change().SetAsync("other", RuleMode.Warn, RuleModeActor.Tenet, Token);

        Assert.Equal(RuleModeChangeOutcome.Changed, changed.Value.Outcome);
        Assert.Equal(RuleMode.Warn, Assert.Single(rules.Saved).Mode);
    }

    [Fact]
    public async Task FR17_AnUnknownId_IsSaidSo_AndNothingIsWritten()
    {
        var changed = await Change().SetAsync("missing", RuleMode.Block, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.UnknownId, changed.Value.Outcome);
        Assert.Equal(["load"], log);
    }

    [Fact]
    public async Task FR17_ARuleFileThatDoesNotLoad_IsAConfigProblem_AndNothingIsWritten()
    {
        rules.Failures.Add(new RuleFileFailure("broken", new Error(ErrorCode.ConfigInvalid, ".tenet/rules/broken.yml: unknown key at line 3.")));

        var changed = await Change().SetAsync("broken", RuleMode.Off, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.NotLoaded, changed.Value.Outcome);
        Assert.Equal(".tenet/rules/broken.yml: unknown key at line 3.", changed.Value.Problem);
        Assert.Equal(["load"], log);
    }

    [Fact]
    public async Task FR17_ARulesFolderFailure_IsAConfigProblem_AndNothingIsWritten()
    {
        rules.LoadFailure = new Error(ErrorCode.ConfigInvalid, "the rules folder holds more than 500 rule files.");

        var changed = await Change().SetAsync(Id, RuleMode.Off, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.NotLoaded, changed.Value.Outcome);
        Assert.Equal("the rules folder holds more than 500 rule files.", changed.Value.Problem);
        Assert.Equal(["load"], log);
    }

    [Fact]
    public async Task FR17_ARuleFileThatCannotBeWritten_IsAFailure_AndTheDatabaseIsNotTouched()
    {
        rules.SaveFailure = new Error(ErrorCode.FileWriteFailed, ".tenet/rules/no-console.yml could not be written.");
        health.Demoted = true;

        var changed = await Change().SetAsync(Id, RuleMode.Block, RuleModeActor.Developer, Token);

        Assert.Equal(ErrorCode.FileWriteFailed, changed.Error.Code);
        Assert.Equal(["load", "save no-console"], log);
    }

    // DECISIONS W4-d T4.9 (2): off must always work, so a database that cannot be used is only a note.
    [Fact]
    public async Task FR17_ADatabaseThatCannotBeOpened_IsANote_AndTheModeIsStillSet()
    {
        var changed = await Change(open: _ => Task.FromResult(Result<RuleModeStores?>.Failure(new Error(ErrorCode.DatabaseBusy, "the database stayed locked."))))
            .SetAsync(Id, RuleMode.Off, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.Changed, changed.Value.Outcome);
        Assert.Equal(["load", "save no-console", "agents"], log);
        Assert.Equal(
            ["the local demotion was not cleared and the rules index was not rebuilt: the database stayed locked."], changed.Value.Notes);
    }

    // No database yet: there is no demotion to clear and no index to rebuild, and none is created.
    [Fact]
    public async Task FR17_WithNoDatabaseYet_OnlyTheRuleFileAndTheBlockAreWritten()
    {
        var changed = await Change(open: _ => Task.FromResult(Result<RuleModeStores?>.Success(null))).SetAsync(Id, RuleMode.Block, RuleModeActor.Developer, Token);

        Assert.Equal(["load", "save no-console", "agents"], log);
        Assert.Empty(changed.Value.Notes);
    }

    [Fact]
    public async Task FR17_EachLaterFailure_IsANote()
    {
        health.ClearFailure = new Error(ErrorCode.DatabaseBusy, "locked once.");
        index.Failure = new Error(ErrorCode.DatabaseBusy, "locked twice.");
        agents.Answer = Result<AgentsBlockWrite>.Failure(new Error(ErrorCode.FileNotEditable, "AGENTS.md has two begin markers (lines 1 and 9)."));

        var changed = await Change().SetAsync(Id, RuleMode.Block, RuleModeActor.Developer, Token);

        Assert.Equal(RuleModeChangeOutcome.Changed, changed.Value.Outcome);
        Assert.Equal(
            [
                "the local demotion of no-console was not cleared: locked once.",
                "the rules index was not rebuilt: locked twice.",
                "AGENTS.md was not updated: AGENTS.md has two begin markers (lines 1 and 9).",
            ],
            changed.Value.Notes);
    }

    // DECISIONS P3-10 (a): with no block, `tenet rule mode` writes nothing to AGENTS.md and says to run tenet init.
    [Fact]
    public async Task FR17_AnAgentsFileWithoutABlock_GivesTheInitNote()
    {
        agents.Answer = Result<AgentsBlockWrite>.Success(new AgentsBlockWrite(AgentsBlockOutcome.NotInstalled, 0));

        var changed = await Change().SetAsync(Id, RuleMode.Block, RuleModeActor.Developer, Token);

        Assert.Equal(["AGENTS.md has no Tenet block, so it does not show this change: run tenet init to add the block."], changed.Value.Notes);
    }

    private RuleModeChange Change(Func<CancellationToken, Task<Result<RuleModeStores?>>>? open = null) => new(
        rules,
        agents,
        open ?? (_ => Task.FromResult(Result<RuleModeStores?>.Success(new RuleModeStores(health, index)))),
        Redactor.Create([]).Value);

    private static RuleFile Rule(string id, RuleMode mode) => new(
        id,
        "No console in src.",
        "Logs go through the logger.",
        mode,
        [new WordsOrigin("Ann")],
        new RuleBacktest(1, 0),
        "Ann",
        new DateOnly(2026, 1, 1),
        new RuleCheck(id, "typescript", ["src/**/*.ts"], JsonDocument.Parse("""{"pattern":"console.log($$$)"}""").RootElement),
        null,
        "Use the logger.");

    private sealed class FakeRules(List<string> log, params RuleFile[] stored) : IRuleFileStore
    {
        public List<RuleFile> Stored { get; } = [.. stored];

        public List<RuleFileFailure> Failures { get; } = [];

        public List<RuleFile> Saved { get; } = [];

        public Error? LoadFailure { get; set; }

        public Error? SaveFailure { get; set; }

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken)
        {
            log.Add("load");
            return Task.FromResult(LoadFailure is { } failure
                ? Result<RuleFileSet>.Failure(failure)
                : Result<RuleFileSet>.Success(new RuleFileSet([.. Stored], [.. Failures])));
        }

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken)
        {
            log.Add("save " + rule.Id);
            if (SaveFailure is { } failure)
            {
                return Task.FromResult(Result.Failure(failure));
            }

            Saved.Add(rule);
            Stored[Stored.FindIndex(existing => existing.Id == rule.Id)] = rule;
            return Task.FromResult(Result.Success());
        }

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet rule mode runs no rule test");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet rule mode runs no rule test");

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet rule mode writes no test file");
    }

    private sealed class FakeAgents(List<string> log) : IAgentsBlockWriter
    {
        public Result<AgentsBlockWrite> Answer { get; set; } = Result<AgentsBlockWrite>.Success(new AgentsBlockWrite(AgentsBlockOutcome.Updated, 0));

        public Task<Result<AgentsBlockWrite>> UpdateAsync(CancellationToken cancellationToken)
        {
            log.Add("agents");
            return Task.FromResult(Answer);
        }

        public Task<Result<AgentsBlockWrite>> InstallAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("only tenet init installs the block");
    }

    private sealed class FakeHealth(List<string> log) : IRuleHealthStore
    {
        public bool Demoted { get; set; }

        public Error? ClearFailure { get; set; }

        public Task<Result<bool>> ClearDemotionAsync(string ruleId, CancellationToken cancellationToken)
        {
            log.Add("clear " + ruleId);
            return Task.FromResult(ClearFailure is { } failure ? Result<bool>.Failure(failure) : Result<bool>.Success(Demoted));
        }

        public Task<Result<IReadOnlyList<RuleHealth>>> ListHealthAsync(DateTimeOffset now, int windowDays, int minSample, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet rule mode does not evaluate health");

        public List<RuleLocalDemotion> Demotions { get; } = [];

        public Task<Result<IReadOnlyList<RuleLocalDemotion>>> ListDemotionsAsync(CancellationToken cancellationToken)
        {
            log.Add("demotions");
            return Task.FromResult(Result<IReadOnlyList<RuleLocalDemotion>>.Success([.. Demotions]));
        }

        public Task<Result<bool>> DemoteAsync(RuleLocalDemotion demotion, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet rule mode never demotes");
    }

    private sealed class FakeIndex(List<string> log) : IRuleIndex
    {
        public List<NewRuleIndexEntry> Entries { get; } = [];

        public Error? Failure { get; set; }

        public Task<Result> ReplaceAllAsync(IReadOnlyList<NewRuleIndexEntry> rules, CancellationToken cancellationToken)
        {
            log.Add("index " + string.Join(',', rules.Select(rule => rule.Id)));
            if (Failure is { } failure)
            {
                return Task.FromResult(Result.Failure(failure));
            }

            Entries.AddRange(rules);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<Rule>>> ListAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used");
    }
}
