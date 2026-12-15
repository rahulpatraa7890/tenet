using Tenet.Checks.FailureMessages;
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

    private readonly FakeRuleFiles rules = new();
    private readonly FakeGit git = new();
    private readonly FakeRunner runner = new();
    private readonly FakeViolations violations = new();
    private readonly FakeEnvironment environment = new();
    private readonly RecordingLogger logger = new();
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    public PreCommitCheckTests()
    {
        rules.Rules.Add(FakeRuleFiles.Rule("no-db", RuleMode.Block));
        git.Staged.AddRange([new DiffHunk("src/a.ts", 2, 1), new DiffHunk("docs/x.md", 1, 1), new DiffHunk("src/gone.ts", 4, 0)]);
        git.WorkingTree.AddRange([new DiffHunk("src/a.ts", 2, 1), new DiffHunk("docs/x.md", 1, 1)]);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR10_TheStagedLinesOfTheStagedFiles_AreChecked_AsPreCommit()
    {
        var response = await RunAsync();

        Assert.Same(HookResponse.Nothing, response);
        var request = Assert.Single(runner.Requests);
        Assert.Equal(
            (Root, ViolationSource.PreCommit, (string?)null, (AiTool?)null, "unknown", false),
            (request.RepositoryRoot, request.Source, request.SessionId, request.Tool, request.Model.Value, request.FindUnusedSuppressions));
        Assert.Equal(["src/a.ts"], request.Files);
        Assert.True(request.ChangedLines!.Contains("src/a.ts", 2));
        Assert.False(request.ChangedLines.Contains("src/a.ts", 3));
        Assert.Equal([("staged", IGitClient.MaxDiffOutputBytes), ("working-tree", IGitClient.MaxDiffOutputBytes)], git.Calls);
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

    // A partly staged file differs between the index and the working tree; checking the working tree would check lines
    // that are not being committed, so it is not checked here, and a note says so (DECISIONS T4.6-b, owner question).
    [Fact]
    public async Task FR10_APartlyStagedFile_IsNotChecked_AndANoteSaysSo()
    {
        git.WorkingTree.Clear();
        git.WorkingTree.Add(new DiffHunk("src/a.ts", 2, 2));

        var response = await RunAsync();

        Assert.Empty(runner.Requests);
        Assert.Equal("tenet: src/a.ts has changes that are not staged; it was not checked here (run tenet check --staged)\n", response.DeveloperNotes);
    }

    [Fact]
    public async Task FR10_NoActiveRule_RunsNoGit()
    {
        rules.Rules.Clear();

        var response = await RunAsync();

        Assert.Same(HookResponse.Nothing, response);
        Assert.Empty(git.Calls);
    }

    [Fact]
    public async Task FR10_NoStagedFileMatchingARule_ChecksNothing()
    {
        git.Staged.RemoveAt(0);

        var response = await RunAsync();

        Assert.Same(HookResponse.Nothing, response);
        Assert.Empty(runner.Requests);
    }

    // SPEC.md §5.2: with checks.changed_lines_only off, every line of the staged files counts.
    [Fact]
    public async Task FR10_ChangedLinesOnlyOff_ChecksEveryLine()
    {
        await RunAsync(changedLinesOnly: false);

        Assert.Null(Assert.Single(runner.Requests).ChangedLines);
    }

    // SPEC.md §4.2: a rules-folder, git or check failure fails open (the adapter exits 0 with a warning).
    [Fact]
    public async Task FR10_AGitFailure_IsTheHooksFailure()
    {
        git.DiffError = new Error(ErrorCode.ProcessOutputTooLarge, "the diff is larger than 16 MiB");

        var result = await Check().RunAsync(new GitHookRequest(HookEvent.PreCommit, Root), Token);

        Assert.Equal(ErrorCode.ProcessOutputTooLarge, result.Error.Code);
    }

    [Fact]
    public async Task FR10_ARulesFolderFailure_IsTheHooksFailure()
    {
        rules.FolderError = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.");

        var result = await Check().RunAsync(new GitHookRequest(HookEvent.PreCommit, Root), Token);

        Assert.False(result.IsSuccess);
    }

    private void Reports(RuleMode mode) => runner.Result = Result<CheckRunResult>.Success(
        new CheckRunResult([FakeRunner.Reported(7, "no-db", "src/a.ts", 2, mode)], [], [], ["no-db"]));

    private PreCommitCheck Check(bool changedLinesOnly = true) =>
        new(Root, rules, git, runner, violations, new FailureMessageRenderer(), redactor, environment, changedLinesOnly, logger);

    private async Task<HookResponse> RunAsync(bool changedLinesOnly = true)
    {
        var result = await Check(changedLinesOnly).RunAsync(new GitHookRequest(HookEvent.PreCommit, Root), Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? "" : result.Error.Message);
        return result.Value;
    }
}
