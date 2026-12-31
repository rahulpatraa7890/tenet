using Tenet.Agent.Review;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Results;
using static Tenet.Agent.Tests.Review.ReviewFakes;

namespace Tenet.Agent.Tests.Review;

// SPEC.md §7.7 "Approve"; DECISIONS P3-9 (c), (d), (e), (g), (o), (q), (r). Hard rule 12: approval writes only after the
// developer's `a`, and only through these steps.
public sealed class RuleApprovalTests
{
    private readonly ReviewFakes fakes = new();

    public RuleApprovalTests()
    {
        fakes.Candidates.Stored[1] = Learned();
        fakes.Corrections.InCluster.AddRange([Silent(S1, Sha1, "db.query(1);", "orders.list();"), Chat(S2, "db.query(2);", null)]);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The steps run in the decided order, and the rule file holds the decided values.
    [Fact]
    public async Task FR09_Approval_WritesTheTestFile_ThenTheRuleFile_ThenApproves_ThenRefreshesIndexAndAgentsBlock()
    {
        var approved = await Approval(RuleMode.Shadow).ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Approved, approved.Value.Kind);
        Assert.Equal(["conflicts", "tests", "save tests", "save rule", "transition Approved", "index", "agents"], fakes.Log);
        var rule = Assert.Single(fakes.Rules.Saved);
        Assert.Equal(
            (CandidateRuleId, "Route files must not call the database.", "Keeps queries in one place.", RuleMode.Shadow, "Ann Example", new DateOnly(2026, 12, 12)),
            (rule.Id, rule.Summary, rule.Rationale, rule.Mode, rule.ApprovedBy, rule.ApprovedAt));
        Assert.Equal(new RuleBacktest(2, 1), rule.Backtest);
        Assert.Equal(("typescript", "db.query($$$)"), (rule.Check.Language, rule.Check.Rule.GetProperty("pattern").GetString()));
        Assert.Equal(["src/routes/**/*.ts"], rule.Check.Files);
        Assert.Equal("Move the call into a repository.", rule.Message);
        Assert.Null(rule.Fix);
        Assert.Equal([SilentGitOrigin.KindText, ChatOrigin.KindText], rule.LearnedFrom.Select(origin => origin.Kind));
        var savedTests = Assert.Single(fakes.Rules.SavedTests);
        Assert.Equal(CandidateRuleId, savedTests.Id);
        Assert.Equal(["orders.list();"], savedTests.Valid);
        Assert.Equal(["db.query(1);", "db.query(2);"], savedTests.Invalid);
        Assert.Equal(RuleCandidateStatus.Approved, fakes.Candidates.Stored[1].Status);
        Assert.Equal([CandidateRuleId], Assert.Single(fakes.Index.Replaced).Select(entry => entry.Id));
    }

    // The in-memory tests run the rule that is written, on the same cases the test file gets; the conflict check gets the valid ones.
    [Fact]
    public async Task FR18_TheRuleTests_RunInMemory_OnTheWouldBeRuleFile_BeforeAnythingIsWritten()
    {
        await Approval().ApproveAsync(1, Token);

        var (check, tests) = Assert.Single(fakes.Tester.Tested);
        Assert.Same(fakes.Rules.Saved[0].Check, check);
        Assert.Equal(CandidateRuleId, tests.Id);
        Assert.Equal(["orders.list();"], tests.Valid);
        Assert.Equal(["db.query(1);", "db.query(2);"], tests.Invalid);
        Assert.Equal(["orders.list();"], Assert.Single(fakes.Conflicts.Asked));
    }

    // A candidate that is gone or no longer proposed is refused; nothing is written.
    [Theory]
    [InlineData(2L)]
    [InlineData(1L)]
    public async Task FR09_ACandidateThatIsNotWaiting_IsRefused(long id)
    {
        fakes.Candidates.Stored[1] = Learned() with { Status = RuleCandidateStatus.Rejected };

        await AssertRefusedAsync(await Approval().ApproveAsync(id, Token), "no longer waiting");
    }

    // DECISIONS P3-9 (c): an unset user.name, or one a rule file cannot hold, refuses approval and says to set it.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ann\nExample")]
    [InlineData("Ann‮Example")]
    public async Task FR09_NoUsableGitUserName_RefusesApproval(string? name)
    {
        fakes.Git.UserName = Result<string?>.Success(name);

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "user.name");
    }

    // A 201-character name cannot be approved_by either; 200 can.
    [Fact]
    public async Task FR09_AGitUserNameOver200Characters_RefusesApproval()
    {
        fakes.Git.UserName = Result<string?>.Success(new string('a', 201));

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "user.name");
    }

    // A git failure stops the session (exit 1).
    [Fact]
    public async Task FR09_AGitFailure_IsAFailure()
    {
        fakes.Git.UserName = Result<string?>.Failure(new Error(ErrorCode.GitFailed, "git failed"));

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ErrorCode.GitFailed, approved.Error.Code);
        Assert.Empty(fakes.Log);
    }

    // DECISIONS P3-9 (d), (x): a rule file of that id (any letter case, loaded or not) is never overwritten; the message
    // asks to edit or remove that file, or to reject the candidate. A folder that cannot be listed refuses too.
    [Fact]
    public async Task FR09_ARuleIdUsedByARuleFile_RefusesApproval_AndNothingIsOverwritten()
    {
        fakes.Rules.InUse = RuleIdUse.RuleFile;

        var approved = await Approval().ApproveAsync(1, Token);

        await AssertRefusedAsync(approved, $".tenet/rules/{CandidateRuleId}.yml already exists");
        Assert.Contains("edit or remove the existing file, or reject the candidate", approved.Value.Message, StringComparison.Ordinal);
    }

    // DECISIONS P3-9 (y): an existing rule test file also means the id is in use.
    [Fact]
    public async Task FR09_ARuleIdUsedByARuleTestFile_RefusesApproval_AndNothingIsOverwritten()
    {
        fakes.Rules.InUse = RuleIdUse.TestFile;

        var approved = await Approval().ApproveAsync(1, Token);

        await AssertRefusedAsync(approved, $".tenet/rules/tests/{CandidateRuleId}.test.yml already exists");
        Assert.Contains("edit or remove the existing file, or reject the candidate", approved.Value.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR09_ARulesFolderFailure_RefusesApproval()
    {
        fakes.Rules.InUseFailure = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.");

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), ".tenet/rules is a link.");
    }

    // DECISIONS P3-9 (w): a rule file that appeared after the pre-check is not overwritten; the test file written is named.
    [Fact]
    public async Task FR09_ARuleFileThatAppearsBeforeTheWrite_RefusesApproval_AndIsNotOverwritten()
    {
        fakes.Rules.CreateFailure = new Error(ErrorCode.RuleIdInUse, $".tenet/rules/{CandidateRuleId}.yml already exists.");

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Refused, approved.Value.Kind);
        Assert.Contains("already exists", approved.Value.Message, StringComparison.Ordinal);
        Assert.Contains($".tenet/rules/tests/{CandidateRuleId}.test.yml was written", approved.Value.Message, StringComparison.Ordinal);
        Assert.Empty(fakes.Rules.Saved);
        Assert.Equal(RuleCandidateStatus.Proposed, fakes.Candidates.Stored[1].Status);
    }

    // Backtest evidence that does not read refuses approval (the rule file's numbers come from it).
    [Fact]
    public async Task FR09_UnreadableBacktestEvidence_RefusesApproval()
    {
        fakes.Candidates.Stored[1] = Learned(backtest: """{"version":2}""");

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "backtest evidence");
    }

    // DECISIONS P3-9 (e): with no invalid example left, approval is refused.
    [Fact]
    public async Task FR18_NoInvalidExampleLeft_RefusesApproval()
    {
        fakes.Corrections.InCluster.Clear();
        fakes.Corrections.InCluster.Add(Silent(S1, Sha1, new string('x', CandidateExamples.MaxExampleBytes + 1), "ok();"));

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "no invalid example");
    }

    // The stored rule must parse as a rule file's check.
    [Fact]
    public async Task FR19_AStoredRuleThatDoesNotParse_RefusesApproval()
    {
        fakes.Parser.Refuse = true;

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "'summary' is too long");
    }

    // SPEC.md §7.7: conflicts refuse approval and are returned to be shown.
    [Fact]
    public async Task FR09_Conflicts_RefuseApproval_AndAreReturned()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Success([new RuleConflict("other-rule", 0, 3)]);

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Refused, approved.Value.Kind);
        Assert.Equal([new RuleConflict("other-rule", 0, 3)], approved.Value.Conflicts);
        Assert.Equal(["conflicts"], fakes.Log);
    }

    // DECISIONS P3-9 (r): a check engine failure stops the session; a rules folder or language problem only refuses.
    [Fact]
    public async Task FR09_ACheckEngineFailureInTheConflictCheck_IsAFailure()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Failure(new Error(ErrorCode.CheckEngineFailed, "ast-grep timed out"));

        Assert.Equal(ErrorCode.CheckEngineFailed, (await Approval().ApproveAsync(1, Token)).Error.Code);
        Assert.Empty(fakes.Rules.Saved);
    }

    // A missing or timed-out ast-grep comes back as a process error; review reports it as a check engine failure (exit 3).
    [Theory]
    [InlineData(ErrorCode.ProcessStartFailed)]
    [InlineData(ErrorCode.Timeout)]
    public async Task FR09_AProcessFailureOfTheCheckEngine_IsACheckEngineFailure(ErrorCode code)
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Failure(new Error(code, "ast-grep did not start"));
        Assert.Equal(ErrorCode.CheckEngineFailed, (await Approval().ApproveAsync(1, Token)).Error.Code);

        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Success([]);
        fakes.Tester.Failure = new Error(code, "ast-grep did not start");
        Assert.Equal(ErrorCode.CheckEngineFailed, (await Approval().ApproveAsync(1, Token)).Error.Code);
        Assert.Empty(fakes.Rules.Saved);
    }

    [Fact]
    public async Task FR09_AnotherConflictCheckFailure_RefusesApproval()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Failure(new Error(ErrorCode.RuleInvalid, "language is not canonical"));

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "language is not canonical");
    }

    // FR-18: failing rule tests refuse approval before any file is written; an engine failure stops the session.
    [Fact]
    public async Task FR18_FailingRuleTests_RefuseApproval_BeforeAnyFileIsWritten()
    {
        fakes.Tester.Problems = ["invalid case 2 is not hit"];

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "invalid case 2 is not hit");
    }

    // DECISIONS W4-e: the candidate's stored fix becomes the rule file's check.fix; it is checked with the stored rule's
    // text rules and the in-memory rule tests apply it.
    [Fact]
    public async Task FR24_Approval_WritesTheCandidatesFix_AsCheckFix_AndTheRuleTestsApplyIt()
    {
        fakes.Candidates.Stored[1] = Learned() with { Fix = "orders.list()" };

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Approved, approved.Value.Kind);
        Assert.Equal("orders.list()", Assert.Single(fakes.Rules.Saved).Fix);
        Assert.Equal("orders.list()", Assert.Single(fakes.Tester.Fixes));
        Assert.Equal("orders.list()", Assert.Single(fakes.Parser.Parsed).Fix);
    }

    // A candidate without a fix gets no check.fix, and its tests run without one.
    [Fact]
    public async Task FR24_Approval_OfACandidateWithoutAFix_WritesNoCheckFix()
    {
        await Approval().ApproveAsync(1, Token);

        Assert.Null(Assert.Single(fakes.Rules.Saved).Fix);
        Assert.Null(Assert.Single(fakes.Tester.Fixes));
    }

    // SPEC.md §7.7 step 4 (DECISIONS W4-e): a fix that fails the rule tests refuses approval like any failing rule test;
    // nothing is written and the candidate stays proposed.
    [Fact]
    public async Task FR24_AFixThatFailsTheRuleTests_RefusesApproval_BeforeAnyFileIsWritten()
    {
        fakes.Candidates.Stored[1] = Learned() with { Fix = "db.query()" };
        fakes.Tester.FixProblems = ["invalid case 1 is still hit after its fix"];

        await AssertRefusedAsync(await Approval().ApproveAsync(1, Token), "invalid case 1 is still hit after its fix");
        Assert.Equal(RuleCandidateStatus.Proposed, fakes.Candidates.Stored[1].Status);
    }

    [Fact]
    public async Task FR18_ACheckEngineFailureInTheRuleTests_IsAFailure()
    {
        fakes.Tester.Failure = new Error(ErrorCode.CheckEngineFailed, "ast-grep is missing");

        Assert.Equal(ErrorCode.CheckEngineFailed, (await Approval().ApproveAsync(1, Token)).Error.Code);
        Assert.Empty(fakes.Rules.Saved);
    }

    // A file that cannot be written stops only this approval; nothing is approved unless both files were written.
    [Fact]
    public async Task FR09_ATestFileThatCannotBeWritten_RefusesApproval_AndNoRuleFileIsWritten()
    {
        fakes.Rules.SaveTestsFailure = new Error(ErrorCode.FileWriteFailed, "disk full");

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Refused, approved.Value.Kind);
        Assert.Contains("disk full", approved.Value.Message, StringComparison.Ordinal);
        Assert.Equal(["conflicts", "tests", "save tests"], fakes.Log);
    }

    [Fact]
    public async Task FR09_ARuleFileThatCannotBeWritten_RefusesApproval_AndTheCandidateStaysProposed()
    {
        fakes.Rules.CreateFailure = new Error(ErrorCode.FileWriteFailed, "disk full");

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Refused, approved.Value.Kind);
        Assert.Equal(["conflicts", "tests", "save tests", "save rule"], fakes.Log);
        Assert.Equal(RuleCandidateStatus.Proposed, fakes.Candidates.Stored[1].Status);
    }

    // A database failure at the transition stops the session (exit 1); DECISIONS P3-9 (z): the message says both files
    // now exist while the candidate is still proposed, and what to do.
    [Fact]
    public async Task FR09_ADatabaseFailureAtTheTransition_IsAFailure_ThatNamesTheWrittenFiles()
    {
        fakes.Candidates.TransitionFailure = new Error(ErrorCode.DatabaseBusy, "The database is busy.");

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ErrorCode.DatabaseBusy, approved.Error.Code);
        Assert.Contains("The database is busy.", approved.Error.Message, StringComparison.Ordinal);
        Assert.Contains($".tenet/rules/{CandidateRuleId}.yml", approved.Error.Message, StringComparison.Ordinal);
        Assert.Contains($".tenet/rules/tests/{CandidateRuleId}.test.yml", approved.Error.Message, StringComparison.Ordinal);
        Assert.Contains("still proposed", approved.Error.Message, StringComparison.Ordinal);
        Assert.Contains("remove both files and approve again", approved.Error.Message, StringComparison.Ordinal);
    }

    // After the transition, a failure is a note and the approval stands; no block in AGENTS.md is a note to run tenet init.
    [Fact]
    public async Task FR09_AnAgentsFileWithNoBlock_IsANote_AndTheApprovalStands()
    {
        fakes.Agents.Answer = Result<AgentsBlockWrite>.Success(new AgentsBlockWrite(AgentsBlockOutcome.NotInstalled, 0));

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Approved, approved.Value.Kind);
        Assert.Contains(approved.Value.Notes, note => note.Contains("tenet init", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR09_AnAgentsBlockFailure_IsANote_AndTheApprovalStands()
    {
        fakes.Agents.Answer = Result<AgentsBlockWrite>.Failure(new Error(ErrorCode.FileNotEditable, "AGENTS.md has two begin markers"));

        var approved = await Approval().ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Approved, approved.Value.Kind);
        Assert.Contains(approved.Value.Notes, note => note.Contains("AGENTS.md has two begin markers", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR09_ARulesFolderFailureAfterTheTransition_IsANote_AndTheIndexIsNotRebuilt()
    {
        // The pre-check load succeeds; the reload after the transition fails.
        var approved = await new RuleApproval(
            fakes.Candidates,
            new ReviewMaterials(fakes.Corrections),
            Draft(RuleMode.Warn),
            fakes.Conflicts,
            fakes.Tester,
            fakes.Rules,
            fakes.Rules,
            Refresh(new FailingAfterSave(fakes.Rules)),
            fakes.Redactor).ApproveAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Approved, approved.Value.Kind);
        Assert.Empty(fakes.Index.Replaced);
        Assert.Contains(approved.Value.Notes, note => note.Contains("rules index", StringComparison.Ordinal));
    }

    private RuleApproval Approval(RuleMode mode = RuleMode.Warn) => new(
        fakes.Candidates,
        new ReviewMaterials(fakes.Corrections),
        Draft(mode),
        fakes.Conflicts,
        fakes.Tester,
        fakes.Rules,
        fakes.Rules,
        Refresh(fakes.Rules),
        fakes.Redactor);

    private ApprovalDraft Draft(RuleMode mode) => new(fakes.Git, fakes.Rules, fakes.Parser, fakes.Clock, mode);

    private ApprovedRulesRefresh Refresh(IRuleFileStore rules) => new(rules, fakes.Index, fakes.Agents, fakes.Redactor);

    private async Task AssertRefusedAsync(Result<ReviewOutcome> approved, string reason)
    {
        Assert.Equal(ReviewOutcomeKind.Refused, approved.Value.Kind);
        Assert.Contains(reason, approved.Value.Message, StringComparison.Ordinal);
        Assert.Empty(fakes.Rules.Saved);
        Assert.Empty(fakes.Rules.SavedTests);
        Assert.DoesNotContain(fakes.Log, entry => entry.StartsWith("transition", StringComparison.Ordinal));
        await Task.CompletedTask;
    }

    // A rule store whose LoadAllAsync fails once a rule has been saved: the reload after the transition.
    private sealed class FailingAfterSave(FakeRules inner) : IRuleFileStore
    {
        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => inner.Saved.Count > 0
            ? Task.FromResult(Result<RuleFileSet>.Failure(new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.")))
            : inner.LoadAllAsync(cancellationToken);

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => inner.SaveAsync(rule, cancellationToken);

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => inner.LoadTestsAsync(ruleId, cancellationToken);

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => inner.LoadAllTestsAsync(cancellationToken);

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> valid, IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> invalid, CancellationToken cancellationToken) =>
            inner.SaveTestsAsync(ruleId, valid, invalid, cancellationToken);
    }
}
