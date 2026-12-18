using Tenet.Checks.FailureMessages;
using Tenet.Checks.Targets;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Hooks;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Hooks.Checks;

namespace Tenet.Hooks.Tests.Checks;

/// <summary>
/// <c>tenet hook git pre-commit</c> (SPEC.md §3.1, §4.2, §4.3, §7.8, §7.16; FR-10, FR-11, FR-21; DECISIONS W4-d T4.6 (2),
/// (3), (6), W4-f T4.6-1, T4.6-4): the staged lines of the staged files, the developer's message (the model's when an agent
/// runs the commit), notices printed for the developer, and <c>TENET_BYPASS</c>.
/// </summary>
public sealed class PreCommitCheckTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-pre-commit-repo");

    private static readonly IReadOnlyList<DiffHunk> StagedHunks = [new DiffHunk("src/a.ts", 2, 1), new DiffHunk("docs/x.md", 1, 1)];

    private readonly FakeRuleFiles rules = new();
    private readonly FakeRunner runner = new();
    private readonly FakeViolations violations = new();
    private readonly FakeEnvironment environment = new();
    private readonly FakeRuleHealth health = new();
    private readonly RecordingLogger logger = new();
    private readonly IRedactor redactor = Redactor.Create([]).Value;
    private Result<CheckTargets> targets = Targets(["src/a.ts", "docs/x.md"]);
    private int selections;
    private Func<string, bool>? selectedOnly;
    private TimeSpan left = TimeSpan.FromSeconds(1);

    public PreCommitCheckTests() => rules.Rules.Add(FakeRuleFiles.Rule("no-db", RuleMode.Block));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The staged selection of tenet check --staged (DECISIONS T4.6-b, W4-d T4.5 (8)): its files a rule matches, its changed
    // lines, and the index content of the files checked from the index.
    [Fact]
    public async Task FR10_TheStagedSelection_IsChecked_AsPreCommit()
    {
        var response = await RunAsync();

        Assert.Same(HookResponse.Nothing, response);
        var request = Assert.Single(runner.Requests);
        Assert.Equal(
            (Root, ViolationSource.PreCommit, (string?)null, (AiTool?)null, (string?)null, false),
            (request.RepositoryRoot, request.Source, request.SessionId, request.Tool, request.SessionModel, request.FindUnusedSuppressions));
        Assert.Equal(["src/a.ts"], request.Files);
        Assert.True(request.ChangedLines!.Contains("src/a.ts", 2));
        Assert.False(request.ChangedLines.Contains("src/a.ts", 3));
        Assert.Equal(1, selections);
    }

    // Review F1 (DECISIONS T4.6-b): a file with unstaged changes is checked from the index, which is what the commit holds.
    [Fact]
    public async Task FR10_APartlyStagedFile_IsCheckedFromTheIndex()
    {
        targets = Targets(["src/a.ts"], new Dictionary<string, string>(StringComparer.Ordinal) { ["src/a.ts"] = "x\ndb.query()\n" });

        var response = await RunAsync();

        Assert.Null(response.DeveloperNotes);
        Assert.Equal("x\ndb.query()\n", Assert.Single(runner.Requests).StagedFiles["src/a.ts"]);
    }

    // DECISIONS T4.5-a9: a selected file that could not be read from the index is a note for the developer.
    [Fact]
    public async Task FR10_AStagedFileThatCouldNotBeChecked_IsANote()
    {
        targets = Result<CheckTargets>.Success(targets.Value with
        {
            Notices = [new HitFilterNotice("src/a.ts", 0, "could not check src/a.ts: its staged content is over 1 MiB")],
        });

        var response = await RunAsync();

        Assert.Equal("tenet: could not check src/a.ts: its staged content is over 1 MiB\n", response.DeveloperNotes);
    }

    // SPEC.md §4.2, §4.3: a block violation stops the commit with the developer's message, which has the tenet wrong line.
    [Fact]
    public async Task FR11_ABlockViolation_StopsTheCommit_WithTheDevelopersMessage()
    {
        Reports(RuleMode.Block);

        var response = await RunAsync();

        Assert.True(response.HasBlockModeViolation);
        Assert.Contains("  False alarm? tenet wrong 7 --reason mismatch|not-wanted", response.ViolationMessage, StringComparison.Ordinal);
        Assert.Empty(violations.Moves);
    }

    [Fact]
    public async Task FR11_AWarnViolation_IsShown_ButDoesNotStopTheCommit()
    {
        Reports(RuleMode.Warn);

        var response = await RunAsync();

        Assert.False(response.HasBlockModeViolation);
        Assert.StartsWith("tenet: 1 rule broken\n", response.ViolationMessage, StringComparison.Ordinal);
    }

    // SPEC.md §4.3 (DECISIONS W4-f T4.6-1): Claude Code sets CLAUDECODE=1 in its Bash tool (confirmed live in T4.6), so an
    // agent that runs git commit gets the model-facing message, without the tenet wrong line.
    [Fact]
    public async Task FR11_AnAgentRunningTheCommit_GetsTheModelsMessage()
    {
        Reports(RuleMode.Block);
        environment.Values["CLAUDECODE"] = "1";

        var response = await RunAsync();

        Assert.True(response.HasBlockModeViolation);
        Assert.DoesNotContain("tenet wrong", response.ViolationMessage, StringComparison.Ordinal);
    }

    // DECISIONS T4.6-Q1 (owner, 2026-12-15): an agent that runs the commit cannot bypass; the block stands and the note is
    // logged, not shown to it.
    [Fact]
    public async Task FR21_TenetBypass_IsNotHonoured_WhenAnAgentRunsTheCommit()
    {
        Reports(RuleMode.Block);
        environment.Values["CLAUDECODE"] = "1";
        environment.Values["TENET_BYPASS"] = "hotfix for the outage";

        var response = await RunAsync();

        Assert.True(response.HasBlockModeViolation);
        Assert.Null(response.DeveloperNotes);
        Assert.Empty(violations.Moves);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("TENET_BYPASS is not honoured when an AI agent runs the commit", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("hotfix", StringComparison.Ordinal));
    }

    // DECISIONS T4.6-e (owner, 2026-12-15): when an agent runs the commit, the notes are logged and only the message is shown.
    [Fact]
    public async Task FR11_WhenAnAgentRunsTheCommit_NotesAreLogged_NotPrinted()
    {
        rules.Failures.Add(new RuleFileFailure("broken", new Error(ErrorCode.RuleInvalid, ".tenet/rules/broken.yml: line 3 is not valid.")));
        runner.Result = Result<CheckRunResult>.Success(new CheckRunResult(
            [FakeRunner.Reported(7, "no-db", "src/a.ts", 2, RuleMode.Block)],
            [new HitFilterNotice("src/a.ts", 2, "suppression for no-db has no reason; not honoured")],
            [],
            ["no-db"]));
        environment.Values["CLAUDECODE"] = "1";
        environment.Values["TENET_BYPASS"] = " ";

        var response = await RunAsync();

        Assert.True(response.HasBlockModeViolation);
        Assert.NotNull(response.ViolationMessage);
        Assert.Null(response.DeveloperNotes);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("line 3 is not valid.", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("src/a.ts:2: suppression for no-db has no reason; not honoured", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("TENET_BYPASS needs a reason; not honoured", StringComparison.Ordinal));
    }

    // DECISIONS W4-d T4.6 (2): TENET_BYPASS marks only the block violations bypassed; the message is still printed, with
    // the final line, and the commit goes on.
    [Fact]
    public async Task FR21_TenetBypass_MarksTheBlockViolationsBypassed_AndAllowsTheCommit()
    {
        runner.Result = Result<CheckRunResult>.Success(new CheckRunResult(
            [
                FakeRunner.Reported(7, "no-db", "src/a.ts", 2, RuleMode.Block),
                FakeRunner.Reported(8, "no-log", "src/a.ts", 3, RuleMode.Warn),
                FakeRunner.Reported(9, "no-db", "src/a.ts", 5, RuleMode.Block),
            ],
            [],
            [],
            ["no-db", "no-log"]));
        environment.Values["TENET_BYPASS"] = "hotfix for the outage";

        var response = await RunAsync();

        Assert.False(response.HasBlockModeViolation);
        Assert.StartsWith("tenet: 3 rules broken\n", response.ViolationMessage, StringComparison.Ordinal);
        Assert.EndsWith("tenet: commit allowed: TENET_BYPASS (2 violation(s) recorded as bypassed)\n", response.DeveloperNotes, StringComparison.Ordinal);
        var move = Assert.Single(violations.Moves);
        Assert.Equal([7L, 9L], move.Ids);
        Assert.Equal((ViolationStatus.Bypassed, "hotfix for the outage"), (move.To, move.Reason));
    }

    // DECISIONS W4-d T4.6 (3): the reason is redacted and cut to 500 characters, never splitting a surrogate pair.
    [Fact]
    public async Task FR21_TheBypassReason_IsRedactedAndCut()
    {
        Reports(RuleMode.Block);
        var aws = "AKIA" + new string('Q', 16);
        environment.Values["TENET_BYPASS"] = aws + " " + new string('x', 480) + "\U0001F600tail";

        await RunAsync();

        var reason = Assert.Single(violations.Moves).Reason!;
        Assert.StartsWith("[REDACTED:aws-key] ", reason, StringComparison.Ordinal);
        Assert.DoesNotContain(aws, reason, StringComparison.Ordinal);
        Assert.True(reason.Length <= 500);
        Assert.False(char.IsHighSurrogate(reason[^1]));
    }

    // DECISIONS W4-d T4.6 (3): an empty or whitespace-only reason is as if unset, with a note.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task FR21_ABypassWithoutAReason_IsNotHonoured(string reason)
    {
        Reports(RuleMode.Block);
        environment.Values["TENET_BYPASS"] = reason;

        var response = await RunAsync();

        Assert.True(response.HasBlockModeViolation);
        Assert.Equal("tenet: TENET_BYPASS needs a reason; not honoured\n", response.DeveloperNotes);
        Assert.Empty(violations.Moves);
    }

    // DECISIONS W4-d T4.6 (6), W4-f T4.6-4: pre-commit prints notices and rule files that did not load for the developer,
    // escaped for the terminal; the exit code follows the violations.
    [Fact]
    public async Task FR10_NoticesAndRuleFilesThatDidNotLoad_ArePrintedForTheDeveloper()
    {
        rules.Failures.Add(new RuleFileFailure("broken", new Error(ErrorCode.RuleInvalid, ".tenet/rules/broken.yml: line 3 is not valid.")));
        runner.Result = Result<CheckRunResult>.Success(new CheckRunResult(
            [], [new HitFilterNotice("src/a\u001b.ts", 2, "suppression for no-db has no reason; not honoured")], [], ["no-db"]));

        var response = await RunAsync();

        Assert.False(response.HasBlockModeViolation);
        Assert.Null(response.ViolationMessage);
        Assert.Equal(
            "tenet: .tenet/rules/broken.yml: line 3 is not valid.\ntenet: src/a\\x1B.ts:2: suppression for no-db has no reason; not honoured\n",
            response.DeveloperNotes);
    }

    [Fact]
    public async Task FR10_NoActiveRule_RunsNoGit()
    {
        rules.Rules.Clear();

        var response = await RunAsync();

        Assert.Same(HookResponse.Nothing, response);
        Assert.Equal(0, selections);
    }

    [Fact]
    public async Task FR10_NoStagedFileMatchingARule_ChecksNothing()
    {
        targets = Targets(["docs/x.md"]);

        var response = await RunAsync();

        Assert.Same(HookResponse.Nothing, response);
        Assert.Empty(runner.Requests);
        Assert.Empty(health.Calls);
    }

    // SPEC.md §5.2: with checks.changed_lines_only off the selection gives no changed lines, and every line counts.
    [Fact]
    public async Task FR10_ChangedLinesOnlyOff_ChecksEveryLine()
    {
        targets = Result<CheckTargets>.Success(targets.Value with { ChangedLines = null });

        await RunAsync();

        Assert.Null(Assert.Single(runner.Requests).ChangedLines);
    }

    // SPEC.md §4.2: a rules-folder, git or check failure fails open (the adapter exits 0 with a warning).
    [Fact]
    public async Task FR10_AGitFailure_IsTheHooksFailure()
    {
        targets = Result<CheckTargets>.Failure(new Error(ErrorCode.ProcessOutputTooLarge, "the diff is larger than 16 MiB"));

        var result = await Check().RunAsync(new GitHookRequest(HookEvent.PreCommit, Root), Token);

        Assert.Equal(ErrorCode.ProcessOutputTooLarge, result.Error.Code);
    }

    // SPEC.md §7.12 (DECISIONS W4-f T4.10-1, T4.10-5): after the check, rule health is evaluated for the rules the run
    // touched, from their file modes, and a demotion is announced to the developer after the other notes.
    [Fact]
    public async Task FR17_AfterTheCheck_RuleHealth_IsEvaluated_AndADemotionIsAnnounced()
    {
        rules.Rules.Add(FakeRuleFiles.Rule("no-log", RuleMode.Warn));
        Reports(RuleMode.Warn);
        health.Demotions.Add(new RuleDemotionNotice("no-db", RuleMode.Warn, 3, 5));

        var response = await RunAsync();

        Assert.False(response.HasBlockModeViolation);
        Assert.Equal(new Dictionary<string, RuleMode>(StringComparer.Ordinal) { ["no-db"] = RuleMode.Block }, Assert.Single(health.Calls));
        Assert.Equal("tenet: rule no-db demoted locally to warn (false alarms 3/5); see tenet review\n", response.DeveloperNotes);
    }

    // A bypass is a false alarm in rule health (SPEC.md §7.16), so health runs after the violations are marked bypassed.
    [Fact]
    public async Task FR17_RuleHealth_RunsAfterABypassIsRecorded()
    {
        Reports(RuleMode.Block);
        environment.Values["TENET_BYPASS"] = "hotfix";
        health.Demotions.Add(new RuleDemotionNotice("no-db", RuleMode.Warn, 3, 5));

        var response = await RunAsync();

        Assert.Single(violations.Moves);
        Assert.Single(health.Calls);
        Assert.EndsWith(
            "tenet: commit allowed: TENET_BYPASS (1 violation(s) recorded as bypassed)\ntenet: rule no-db demoted locally to warn (false alarms 3/5); see tenet review\n",
            response.DeveloperNotes,
            StringComparison.Ordinal);
    }

    // A demotion is never shown to a model (SPEC.md §7.12; DECISIONS T4.6-e): when an agent runs the commit it is logged.
    [Fact]
    public async Task FR17_WhenAnAgentRunsTheCommit_ADemotionIsLogged_NotPrinted()
    {
        Reports(RuleMode.Warn);
        environment.Values["CLAUDECODE"] = "1";
        health.Demotions.Add(new RuleDemotionNotice("no-db", RuleMode.Warn, 3, 5));

        var response = await RunAsync();

        Assert.Single(health.Calls);
        Assert.Null(response.DeveloperNotes);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("rule no-db demoted locally to warn", StringComparison.Ordinal));
    }

    // SPEC.md §3.3: with less than 200 ms of work time left, health is skipped and the check's result stands.
    [Fact]
    public async Task FR17_WithLessThan200MsLeft_RuleHealth_IsSkipped()
    {
        Reports(RuleMode.Warn);
        left = TimeSpan.FromMilliseconds(199);

        var response = await RunAsync();

        Assert.NotNull(response.ViolationMessage);
        Assert.Empty(health.Calls);
    }

    // Owner decision 2026-12-18 (DECISIONS T4.6-i): SQLite does not observe cancellation, so when the commit is blocked
    // (a block violation, no accepted bypass) rule health does not start; the skip is logged and the block stays. The fake
    // blocks its thread and ignores its token, as a locked database would.
    [Fact]
    public async Task FR11_ABlockedCommit_SkipsRuleHealth_AndLogsIt()
    {
        Reports(RuleMode.Block);
        health.BlocksThread = true;

        var response = await RunAsync();

        Assert.True(response.HasBlockModeViolation);
        Assert.Empty(health.Calls);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("rule health was skipped: the hook's result is a block", StringComparison.Ordinal));
    }

    // Review F2: the selection is narrowed to the files some rule matches before any staged content is read.
    [Fact]
    public async Task FR10_TheSelection_IsNarrowedToTheFilesARuleMatches_BeforeItIsRead()
    {
        await RunAsync();

        Assert.NotNull(selectedOnly);
        Assert.True(selectedOnly("src/a.ts"));
        Assert.False(selectedOnly("docs/x.md"));
    }

    // What the staged selection does with the filter it is given: it keeps only the files (and their notices) it accepts.
    private static Result<CheckTargets> Narrowed(Result<CheckTargets> targets, Func<string, bool> include) =>
        !targets.IsSuccess
            ? targets
            : Result<CheckTargets>.Success(targets.Value with
            {
                Files = [.. targets.Value.Files.Where(include)],
                Notices = [.. targets.Value.Notices.Where(notice => include(notice.File))],
            });

    private static Result<CheckTargets> Targets(string[] files, Dictionary<string, string>? staged = null) =>
        Result<CheckTargets>.Success(new CheckTargets(
            files, ChangedLines.FromDiff(StagedHunks, files, []), staged ?? new Dictionary<string, string>(StringComparer.Ordinal)));

    [Fact]
    public async Task FR10_ARulesFolderFailure_IsTheHooksFailure()
    {
        rules.FolderError = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.");

        var result = await Check().RunAsync(new GitHookRequest(HookEvent.PreCommit, Root), Token);

        Assert.False(result.IsSuccess);
    }

    private void Reports(RuleMode mode) => runner.Result = Result<CheckRunResult>.Success(
        new CheckRunResult([FakeRunner.Reported(7, "no-db", "src/a.ts", 2, mode)], [], [], ["no-db"]));

    private PreCommitCheck Check() => new(
        Root,
        rules,
        (include, _) =>
        {
            selections++;
            selectedOnly = include;
            return Task.FromResult(Narrowed(targets, include));
        },
        runner,
        violations,
        new FailureMessageRenderer(),
        redactor,
        environment,
        new RuleHealthStep(health, new HookStepRunner(() => left, logger), logger),
        logger);

    private async Task<HookResponse> RunAsync()
    {
        var result = await Check().RunAsync(new GitHookRequest(HookEvent.PreCommit, Root), Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? "" : result.Error.Message);
        return result.Value;
    }
}
