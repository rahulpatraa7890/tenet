using Microsoft.Extensions.Logging;
using Tenet.Checks.FailureMessages;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Hooks.Checks;

namespace Tenet.Hooks.Tests.Checks;

/// <summary>
/// The check of <c>tenet hook claude-code post-tool-use</c> (SPEC.md §3.1, §4.2, §4.3, §7.8; FR-10, FR-11; DECISIONS W4-d
/// T4.6 (1), (6), W4-f T4.6-2 … T4.6-4): the edited file, changed lines only, with the session's stored model; the
/// model-facing message on violations; notices and rule files that do not load are logged, never sent to the model.
/// </summary>
public sealed class EditCheckTests
{
    private const string SessionId = "s-1";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-edit-check-repo");
    private static readonly string FileA = Path.Combine(Root, "src", "a.ts");

    private readonly FakeRuleFiles rules = new();
    private readonly FakeSessions sessions = new();
    private readonly FakeFiles files = new();
    private readonly FakeRunner runner = new();
    private readonly RecordingLogger logger = new();
    private readonly List<ChangedLines> guardedEdits = [];
    private readonly TouchedRules touched = new();
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    public EditCheckTests()
    {
        rules.Rules.Add(FakeRuleFiles.Rule("no-db", RuleMode.Warn));
        files.Texts[FileA] = "x\ndb.query()\n";
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR10_AnEdit_IsChecked_OnTheEditedFile_ChangedLinesOnly_WithTheSessionsStoredModel()
    {
        sessions.Stored[SessionId] = new Session(SessionId, AiTool.ClaudeCode, "claude-haiku-5-5", null, 0, DateTimeOffset.UnixEpoch, null, SessionStatus.Active);

        var response = await RunAsync(HookEdit.Lines(FileA, [2, 3]));

        Assert.Same(HookResponse.Nothing, response);
        var request = Assert.Single(runner.Requests);
        Assert.Equal(
            (Root, "src/a.ts", ViolationSource.Hook, SessionId, (AiTool?)AiTool.ClaudeCode, "claude-haiku-5-5", false),
            (request.RepositoryRoot, Assert.Single(request.Files), request.Source, request.SessionId, request.Tool, request.SessionModel, request.FindUnusedSuppressions));
        Assert.Equal(["no-db"], request.Rules.Select(rule => rule.Id));
        Assert.True(request.ChangedLines!.Contains("src/a.ts", 2));
        Assert.False(request.ChangedLines.Contains("src/a.ts", 1));

        // The suppression guard gets the same lines: a comment the edit wrote is not honoured (DECISIONS W4-f T4.6-3).
        var guarded = Assert.Single(guardedEdits);
        Assert.True(guarded.Contains("src/a.ts", 3));
        Assert.False(guarded.Contains("src/a.ts", 4));
    }

    // SPEC.md §7.9 (DECISIONS W4-f T4.6-2): a session not stored yet (its first call) is checked with the model unknown.
    [Fact]
    public async Task FR13_ASessionNotStoredYet_IsCheckedWithTheModelUnknown()
    {
        await RunAsync(HookEdit.Lines(FileA, [2]));

        Assert.Null(Assert.Single(runner.Requests).SessionModel);
    }

    [Fact]
    public async Task FR10_AWriteThatCreatedTheFile_IsCheckedOnEveryLine()
    {
        await RunAsync(HookEdit.WholeFile(FileA));

        Assert.True(Assert.Single(runner.Requests).ChangedLines!.Contains("src/a.ts", 500));
    }

    // SPEC.md §5.2: with checks.changed_lines_only off, every line of the file counts; the guard still uses the edit's lines.
    [Fact]
    public async Task FR10_ChangedLinesOnlyOff_ChecksEveryLine_ButTheGuardKeepsTheEditsLines()
    {
        await RunAsync(HookEdit.Lines(FileA, [2]), changedLinesOnly: false);

        Assert.Null(Assert.Single(runner.Requests).ChangedLines);
        Assert.True(Assert.Single(guardedEdits).Contains("src/a.ts", 2));
    }

    // SPEC.md §4.2, §4.3: warn and block violations go to the model, rendered for the Model audience (no tenet wrong line).
    [Theory]
    [InlineData(RuleMode.Warn, false)]
    [InlineData(RuleMode.Block, true)]
    public async Task FR11_Violations_AreRenderedForTheModel(RuleMode mode, bool block)
    {
        runner.Result = Result<CheckRunResult>.Success(new CheckRunResult([FakeRunner.Reported(7, "no-db", "src/a.ts", 2, mode)], [], [], ["no-db"]));

        var response = await RunAsync(HookEdit.Lines(FileA, [2]));

        Assert.Equal("tenet: 1 rule broken\n[no-db] src/a.ts:2\n  Use a repository.\n", response.ViolationMessage);
        Assert.Equal(block, response.HasBlockModeViolation);
        Assert.DoesNotContain("tenet wrong", response.ViolationMessage, StringComparison.Ordinal);
        Assert.Null(response.DeveloperNotes);
    }

    // DECISIONS W4-f T4.6-4: hit-filter notices are logged, never sent to the model.
    [Fact]
    public async Task FR11_Notices_AreLogged_NeverSentToTheModel()
    {
        runner.Result = Result<CheckRunResult>.Success(new CheckRunResult(
            [], [new HitFilterNotice("src/a.ts", 2, "suppression for no-db has no reason; not honoured")], [], ["no-db"]));

        var response = await RunAsync(HookEdit.Lines(FileA, [2]));

        Assert.Same(HookResponse.Nothing, response);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("suppression for no-db has no reason; not honoured", StringComparison.Ordinal));
    }

    // DECISIONS W4-d T4.6 (6), W4-f T4.6-4: a rule file that does not load is logged; the other rules are still checked.
    [Fact]
    public async Task FR10_ARuleFileThatDoesNotLoad_IsLogged_AndTheOtherRulesAreChecked()
    {
        rules.Failures.Add(new RuleFileFailure("broken", new Error(ErrorCode.RuleInvalid, ".tenet/rules/broken.yml: line 3 is not valid.")));

        var response = await RunAsync(HookEdit.Lines(FileA, [2]));

        Assert.Same(HookResponse.Nothing, response);
        Assert.Single(runner.Requests);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("broken.yml", StringComparison.Ordinal));
    }

    // DECISIONS W4-d T4.6 (6): a rules-folder failure fails open.
    [Fact]
    public async Task FR10_ARulesFolderFailure_FailsOpen()
    {
        rules.FolderError = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.");

        var result = await new EditCheck(Root, rules, sessions, files, RunnerFor, new FailureMessageRenderer(), redactor, true, touched, logger)
            .RunAsync(Request(HookEdit.Lines(FileA, [2])), Token);

        Assert.False(result.IsSuccess);
        Assert.Empty(runner.Requests);
    }

    // DECISIONS W4-d T4.6 (6): outside the repository root, a link, a missing file or a file no rule matches: no ast-grep start, nothing.
    public static TheoryData<string> FilesNotChecked => new()
    {
        Path.Combine(Path.GetTempPath(), "elsewhere", "src", "a.ts"),
        Path.Combine(Root, "src", "link.ts"),
        Path.Combine(Root, "src", "missing.ts"),
        Path.Combine(Root, "docs", "a.md"),
        Root,
    };

    [Theory]
    [MemberData(nameof(FilesNotChecked))]
    public async Task FR10_AFileOutsideTheRootALinkOrMatchingNoRule_IsNotChecked(string path)
    {
        files.Links.Add(Path.Combine(Root, "src", "link.ts"));
        files.Texts[Path.Combine(Root, "docs", "a.md")] = "text\n";

        var response = await RunAsync(HookEdit.Lines(path, [1]));

        Assert.Same(HookResponse.Nothing, response);
        Assert.Empty(runner.Requests);
    }

    // SPEC.md §7.8 (Details): a file over the read limit is still checked; its hits get the empty hash.
    [Fact]
    public async Task FR10_AFileOverTheReadLimit_IsStillChecked()
    {
        files.TooLarge.Add(FileA);

        await RunAsync(HookEdit.Lines(FileA, [2]));

        Assert.Single(runner.Requests);
    }

    // No rule that is not off: nothing is read or run, even for an unreadable edit.
    [Fact]
    public async Task FR10_NoActiveRule_DoesNothing()
    {
        rules.Rules.Clear();
        rules.Rules.Add(FakeRuleFiles.Rule("no-db", RuleMode.Off));

        var response = await RunAsync(HookEdit.Unreadable);

        Assert.Same(HookResponse.Nothing, response);
        Assert.Empty(runner.Requests);
    }

    // DECISIONS W4-d T4.6 (1): a missing or malformed patch runs no check, is logged and fails open.
    [Fact]
    public async Task FR10_AnUnreadableEdit_RunsNoCheck_IsLogged_AndFailsOpen()
    {
        var result = await new EditCheck(Root, rules, sessions, files, RunnerFor, new FailureMessageRenderer(), redactor, true, touched, logger)
            .RunAsync(Request(HookEdit.Unreadable), Token);

        Assert.Equal(ErrorCode.HookPayloadInvalid, result.Error.Code);
        Assert.Empty(runner.Requests);
        Assert.NotEmpty(logger.Entries);
    }

    // SPEC.md §7.12 (DECISIONS W4-f T4.10-1): the rules the run checked, with the modes their files set, are kept for the
    // rule-health step at the end of the call.
    [Fact]
    public async Task FR17_TheRulesTheRunChecked_AreKeptForRuleHealth_WithTheirFileModes()
    {
        rules.Rules.Add(FakeRuleFiles.Rule("no-log", RuleMode.Block));
        runner.Result = Result<CheckRunResult>.Success(new CheckRunResult([], [], [], ["no-log"]));

        await RunAsync(HookEdit.Lines(FileA, [2]));

        Assert.Equal(new Dictionary<string, RuleMode>(StringComparer.Ordinal) { ["no-log"] = RuleMode.Block }, touched.FileModes);
    }

    // A call about no edit (another tool, another event) checks nothing.
    [Fact]
    public async Task FR10_ACallAboutNoEdit_ChecksNothing()
    {
        var response = await RunAsync(null);

        Assert.Same(HookResponse.Nothing, response);
        Assert.Empty(runner.Requests);
    }

    // SPEC.md §4.2: a check failure (engine, database) is the hook's failure, which fails open.
    [Fact]
    public async Task FR10_ACheckFailure_IsTheHooksFailure()
    {
        runner.Result = Result<CheckRunResult>.Failure(new Error(ErrorCode.CheckEngineFailed, "ast-grep failed"));

        var result = await new EditCheck(Root, rules, sessions, files, RunnerFor, new FailureMessageRenderer(), redactor, true, touched, logger)
            .RunAsync(Request(HookEdit.Lines(FileA, [2])), Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    private FakeRunner RunnerFor(ChangedLines edit)
    {
        guardedEdits.Add(edit);
        return runner;
    }

    private async Task<HookResponse> RunAsync(HookEdit? edit, bool changedLinesOnly = true)
    {
        var result = await new EditCheck(Root, rules, sessions, files, RunnerFor, new FailureMessageRenderer(), redactor, changedLinesOnly, touched, logger)
            .RunAsync(Request(edit), Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? "" : result.Error.Message);
        return result.Value;
    }

    private static AgentHookRequest Request(HookEdit? edit) =>
        new(HookEvent.PostToolUse, Root, AiTool.ClaudeCode, SessionId, null, null, edit);
}
