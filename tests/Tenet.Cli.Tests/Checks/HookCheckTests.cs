using System.Text;
using System.Text.Json.Nodes;
using Tenet.Cli.Tests.Capture;
using Tenet.Core.Processes;

namespace Tenet.Cli.Tests.Checks;

/// <summary>
/// T4.6 end to end through the slim composition root, with the bundled ast-grep, on a real temp git repository (SPEC.md
/// §3.1, §3.3, §4.2, §4.3, §7.8, §7.16; FR-10, FR-11, FR-21): <c>tenet hook claude-code post-tool-use</c> checks the lines
/// the edit wrote and tells the model (exit 2); <c>tenet hook git pre-commit</c> checks the staged lines, stops a commit
/// on a block violation, and honours <c>TENET_BYPASS</c> with a reason.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HookCheckTests : IDisposable
{
    private const string NoConsole = """
        id: no-console
        summary: No console.log in src.
        rationale: Logs go through the logger.
        mode: {mode}
        learned_from:
          - kind: words
            by: you
        backtest:
          past_catches: 0
          current_hits: 0
        approved_by: you
        approved_at: 2026-12-11
        check:
          engine: ast-grep
          language: typescript
          files: ["src/**"]
          rule:
            pattern: console.log($$$)
        message: Use the logger from src/log.ts instead.

        """;

    private const string ModelMessage = "tenet: 1 rule broken\n[no-console] src/a.ts:2\n  Use the logger from src/log.ts instead.\n";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly TestEnvironment environment = new();

    public HookCheckTests() => Rule("warn");

    private string HandoffPath => Path.Combine(repository.Root, ".tenet", "HANDOFF.md");

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose() => repository.Dispose();

    // FR-10, FR-11: an edit that writes a violating line is checked at once; the model gets the §4.3 message on stderr
    // with exit 2, without the tenet wrong line; the violation is recorded with the source hook, and capture still runs.
    [Fact]
    public async Task FR10_FR11_AnEditThatBreaksARule_IsReportedToTheModel()
    {
        Write("src/a.ts", "const a = 1;\nconsole.log(a);\n");

        var result = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 2));

        Assert.Equal((2, "", ModelMessage), result);
        Assert.Equal("hook|open|warn|unknown", await repository.ScalarAsync("SELECT source || '|' || status || '|' || mode || '|' || model FROM violations;"));
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    // FR-10: only the lines the edit wrote are checked; a violation on another line is not reported.
    [Fact]
    public async Task FR10_AViolationOnALineTheEditDidNotWrite_IsNotReported()
    {
        Write("src/a.ts", "const a = 1;\nconsole.log(a);\n");

        var result = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 1));

        Assert.Equal((0, "", ""), result);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    // SPEC.md §7.8 step 6: the same edit delivered twice records one violation and gives the same result.
    [Fact]
    public async Task FR10_TheSameEditDeliveredTwice_RecordsOneViolation()
    {
        Write("src/a.ts", "const a = 1;\nconsole.log(a);\n");

        var first = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 2));
        var second = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 2));

        Assert.Equal(first, second);
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    // DECISIONS W4-f T4.6-3: a tenet-ignore comment the edit wrote is not honoured; one the edit did not write is.
    [Theory]
    [InlineData(new[] { 2, 3 }, 2)]
    [InlineData(new[] { 3 }, 0)]
    public void FR12_ASuppressionTheEditWrote_IsNotHonoured(int[] written, int exitCode)
    {
        Write("src/a.ts", "const a = 1;\n// tenet-ignore: no-console kept for the demo\nconsole.log(a);\n");

        var (actual, _, _) = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", written));

        Assert.Equal(exitCode, actual);
    }

    // SPEC.md §4.1: a block rule reaches the model the same way; the edit has already happened.
    [Fact]
    public void FR11_ABlockViolation_IsReportedToTheModel_WithExit2()
    {
        Rule("block");
        Write("src/a.ts", "const a = 1;\nconsole.log(a);\n");

        Assert.Equal((2, "", ModelMessage), repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 2)));
    }

    // DECISIONS W4-f T4.6-2: a capture failure after the check is only logged; with no violation the hook exits 0.
    [Fact]
    public async Task FR01_ACaptureFailureAfterTheCheck_IsOnlyLogged()
    {
        Write("src/a.ts", "const a = 1;\n");
        repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 1));
        repository.WriteFixtureTranscript();

        (int ExitCode, string Stdout, string Stderr) result;
        await using (var holder = await repository.Connections.OpenAsync(Token))
        await using (holder.BeginTransaction(deferred: false))
        {
            result = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 1));
        }

        Assert.Equal((0, "", ""), result);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
    }

    // FR-10, FR-11, SPEC.md §4.2: a staged block violation stops the commit with the developer's message (tenet wrong line).
    [Fact]
    public async Task FR10_FR11_PreCommit_AStagedBlockViolation_StopsTheCommit()
    {
        Rule("block");
        Stage("src/a.ts", "const a = 1;\nconsole.log(a);\n");

        var (exitCode, stdout, stderr) = PreCommit();

        Assert.Equal((1, ""), (exitCode, stdout));
        var id = await repository.ScalarAsync("SELECT id FROM violations;");
        Assert.Equal(ModelMessage + $"  False alarm? tenet wrong {id} --reason mismatch|not-wanted\n", stderr);
        Assert.Equal("pre-commit|open|unknown", await repository.ScalarAsync("SELECT source || '|' || status || '|' || model FROM violations;"));
    }

    // SPEC.md §4.1: a warn violation is shown at pre-commit but does not stop the commit.
    [Fact]
    public void FR11_PreCommit_AWarnViolation_IsShown_AndTheCommitGoesOn()
    {
        Stage("src/a.ts", "const a = 1;\nconsole.log(a);\n");

        var (exitCode, _, stderr) = PreCommit();

        Assert.Equal(0, exitCode);
        Assert.StartsWith(ModelMessage, stderr, StringComparison.Ordinal);
    }

    // DECISIONS W4-f T4.6-1: an agent that runs git commit (CLAUDECODE=1) gets the model's message, with no tenet wrong line.
    [Fact]
    public void FR11_PreCommit_RunByAnAgent_GetsTheModelsMessage()
    {
        Rule("block");
        Stage("src/a.ts", "const a = 1;\nconsole.log(a);\n");
        environment.Values["CLAUDECODE"] = "1";

        Assert.Equal((1, "", ModelMessage), PreCommit());
    }

    // FR-21, DECISIONS W4-d T4.6 (2): TENET_BYPASS with a reason lets the commit go on and records the block violation as
    // bypassed, with the message and the final line.
    [Fact]
    public async Task FR21_PreCommit_TenetBypass_AllowsTheCommit_AndRecordsTheBypass()
    {
        Rule("block");
        Stage("src/a.ts", "const a = 1;\nconsole.log(a);\n");
        environment.Values["TENET_BYPASS"] = "hotfix for the outage";

        var (exitCode, _, stderr) = PreCommit();

        Assert.Equal(0, exitCode);
        Assert.EndsWith("tenet: commit allowed: TENET_BYPASS (1 violation(s) recorded as bypassed)\n", stderr, StringComparison.Ordinal);
        Assert.Equal("bypassed|hotfix for the outage", await repository.ScalarAsync("SELECT status || '|' || reason FROM violations;"));
    }

    // DECISIONS T4.6-Q1, T4.6-e (owner, 2026-12-15): an agent that runs the commit cannot bypass, and sees only the message.
    [Fact]
    public async Task FR21_PreCommit_RunByAnAgent_TenetBypassIsNotHonoured()
    {
        Rule("block");
        Stage("src/a.ts", "const a = 1;\nconsole.log(a);\n");
        environment.Values["CLAUDECODE"] = "1";
        environment.Values["TENET_BYPASS"] = "hotfix for the outage";

        Assert.Equal((1, "", ModelMessage), PreCommit());
        Assert.Equal("open", await repository.ScalarAsync("SELECT status FROM violations;"));
    }

    // Review F2 (DECISIONS T4.6-d): a NUL in the edited path runs no check and fails open, and capture still runs.
    [Fact]
    public async Task FR10_AnEditedPathWithANul_FailsOpen_AndStillCaptures()
    {
        var payload = JsonNode.Parse(Encoding.UTF8.GetString(Edit("src/a.ts", 1)))!.AsObject();
        payload["tool_input"]!["file_path"] = Path.Combine(repository.Root, "src", "a\0.ts");

        var (exitCode, stdout, stderr) = repository.Hook("claude-code", "post-tool-use", Encoding.UTF8.GetBytes(payload.ToJsonString()));

        Assert.Equal((1, ""), (exitCode, stdout));
        Assert.StartsWith("tenet: hook stopped: ", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("internal error", stderr, StringComparison.Ordinal);
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    // Review F1 (DECISIONS T4.6-b rejected): a staged violating line rewritten in place in the working tree is what the
    // commit holds, so pre-commit checks the staged content (the index blob, as tenet check --staged does) and stops it.
    [Fact]
    public async Task FR10_PreCommit_AStagedLineRewrittenInTheWorkingTree_IsCheckedFromTheIndex()
    {
        Rule("block");
        Stage("src/a.ts", "const a = 1;\nconsole.log(a);\n");
        Write("src/a.ts", "const a = 1;\nconst b = a;\n");

        var (exitCode, stdout, stderr) = PreCommit();

        Assert.Equal((1, ""), (exitCode, stdout));
        Assert.StartsWith(ModelMessage, stderr, StringComparison.Ordinal);
        Assert.Equal("pre-commit|open|src/a.ts|2", await repository.ScalarAsync("SELECT source || '|' || status || '|' || file || '|' || line FROM violations;"));
    }

    // SPEC.md §7.12 (DECISIONS W4-f T4.10-1, T4.10-5, T4.6-h): after the check, pre-commit evaluates rule health for the
    // rules it ran and announces a demotion to the developer after the message.
    [Fact]
    public void FR17_PreCommit_EvaluatesRuleHealth_AndAnnouncesADemotion()
    {
        Write(".tenet/config.yml", "version: 1\nrules:\n  health_min_sample: 1\n  max_false_alarm_rate: 0.10\n");
        Stage("src/a.ts", "console.log(1);\n// tenet-ignore: no-console reviewed\nconsole.log(2);\n");

        var (exitCode, stdout, stderr) = PreCommit();

        Assert.Equal((0, ""), (exitCode, stdout));
        Assert.StartsWith("tenet: 1 rule broken\n", stderr, StringComparison.Ordinal);
        Assert.EndsWith("tenet: rule no-console demoted locally to shadow (false alarms 1/2); see tenet review\n", stderr, StringComparison.Ordinal);
    }

    // Review F4 (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.10-1, T4.10-5): post-tool-use evaluates rule health for the rules
    // its check touched, as its last step; the demotion is applied and only logged, never shown to the model. Line 3's
    // suppression (a comment the edit did not write) is honoured and counts as a false alarm.
    [Fact]
    public async Task FR17_PostToolUse_EvaluatesRuleHealth_ForTheTouchedRules()
    {
        Write(".tenet/config.yml", "version: 1\nrules:\n  health_min_sample: 1\n  max_false_alarm_rate: 0.10\n");
        Write("src/a.ts", "console.log(1);\n// tenet-ignore: no-console reviewed\nconsole.log(2);\n");

        var (exitCode, stdout, stderr) = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 1, 3));

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.DoesNotContain("demoted", stderr, StringComparison.Ordinal);
        Assert.Equal("no-console|shadow", await repository.ScalarAsync("SELECT rule_id || '|' || demoted_to FROM rule_local_demotions;"));
    }

    // Owner decision 2026-12-18 (DECISIONS T4.6-i): with a block result, post-tool-use does not start rule health (SQLite
    // does not observe cancellation, so health could overrun the stop point and lose exit 2); health waits for the next check.
    [Fact]
    public async Task FR11_PostToolUse_ABlockResult_SkipsRuleHealth()
    {
        Rule("block");
        Write(".tenet/config.yml", "version: 1\nrules:\n  health_min_sample: 1\n  max_false_alarm_rate: 0.10\n");
        Write("src/a.ts", "console.log(1);\n// tenet-ignore: no-console reviewed\nconsole.log(2);\n");

        var (exitCode, _, _) = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 1, 3));

        Assert.Equal(2, exitCode);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
    }

    // FR-14 (SPEC.md §3.3, §7.10): an edit that breaks no rule rewrites the handoff after the check and the capture.
    [Fact]
    public void FR14_PostToolUse_ACleanEdit_WritesTheHandoff()
    {
        Rule("block");
        Write("src/a.ts", "const a = 1;\n");

        Assert.Equal((0, "", ""), repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 1)));
        Assert.StartsWith("# Handoff\n## Session " + CaptureRepository.SessionId, File.ReadAllText(HandoffPath), StringComparison.Ordinal);
    }

    // Owner decision 2026-12-18 (DECISIONS T4.6-i, T5.4-r2): with a block result the handoff does not start, so a slow one
    // can never turn exit 2 into a fail-open exit; the skip is logged. The session is stored first, so a handoff that did
    // start would have a section to write.
    [Fact]
    public void FR14_FR11_PostToolUse_ABlockResult_WritesNoHandoff_AndLogsTheSkip()
    {
        Rule("block");
        Write("src/a.ts", "const a = 1;\nconsole.log(a);\n");
        repository.Hook("claude-code", "session-start", repository.Payload("SessionStart"));

        Assert.Equal((2, "", ModelMessage), repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 2)));
        Assert.False(File.Exists(HandoffPath));
        var log = string.Concat(Directory.GetFiles(Path.Combine(repository.Root, ".tenet", "logs")).Select(File.ReadAllText));
        Assert.Contains("handoff was skipped: the hook's result is a block", log, StringComparison.Ordinal);
    }

    // Owner decision 2026-12-24 (DECISIONS T4.6-j): with a block result, post-tool-use does not start capture either (its
    // SQLite writes could overrun the stop point and lose exit 2). Nothing is lost: the next hook of the session, an edit
    // that is not blocked or stop, reads every skipped transcript line.
    [Theory]
    [InlineData("post-tool-use")]
    [InlineData("stop")]
    public async Task FR11_FR01_PostToolUse_ABlockResult_SkipsCapture_AndTheNextHookIngestsTheLines(string nextHook)
    {
        Rule("block");
        Write("src/a.ts", "const a = 1;\nconsole.log(a);\n");
        repository.WriteFixtureTranscript();

        var blocked = repository.Hook("claude-code", "post-tool-use", Edit("src/a.ts", 2));

        Assert.Equal((2, "", ModelMessage), blocked);
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM violations;"));
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));

        var next = repository.Hook("claude-code", nextHook, nextHook == "stop" ? repository.Payload("Stop") : Edit("src/a.ts", 1));

        Assert.Equal((0, "", ""), next);
        Assert.Equal(7L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
    }

    // The same at pre-commit: a blocked commit does not start rule health, and the block stays.
    [Fact]
    public async Task FR11_PreCommit_ABlockedCommit_SkipsRuleHealth()
    {
        Rule("block");
        Write(".tenet/config.yml", "version: 1\nrules:\n  health_min_sample: 1\n  max_false_alarm_rate: 0.10\n");
        Stage("src/a.ts", "console.log(1);\n// tenet-ignore: no-console reviewed\nconsole.log(2);\n");

        var (exitCode, _, stderr) = PreCommit();

        Assert.Equal(1, exitCode);
        Assert.DoesNotContain("demoted", stderr, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
    }

    // A partly staged file is checked from the index: an unstaged violation in it is not part of the commit.
    [Fact]
    public void FR10_PreCommit_AnUnstagedViolationInAPartlyStagedFile_IsNotChecked()
    {
        Rule("block");
        Stage("src/a.ts", "const a = 1;\n");
        Write("src/a.ts", "const a = 1;\nconsole.log(a);\n");

        Assert.Equal((0, "", ""), PreCommit());
    }

    // Only staged lines count: an unstaged violation in another file is not checked at pre-commit.
    [Fact]
    public void FR10_PreCommit_UnstagedFiles_AreNotChecked()
    {
        Rule("block");
        Write("src/a.ts", "console.log(1);\n");

        Assert.Equal((0, "", ""), PreCommit());
    }

    public sealed class TestEnvironment : IEnvironmentVariables
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

        public string? Get(string name) => Values.GetValueOrDefault(name);
    }

    private (int ExitCode, string Stdout, string Stderr) PreCommit()
    {
        using var stdin = new MemoryStream();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = HookCompositionRoot.Run(
            ["hook", "git", "pre-commit"],
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(120),
            () => stdin,
            stdout,
            stderr,
            () => repository.Root,
            repository.GitProcesses,
            null,
            environment);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private void Rule(string mode) => Write(".tenet/rules/no-console.yml", NoConsole.Replace("{mode}", mode, StringComparison.Ordinal));

    private void Write(string relativePath, string text)
    {
        var path = Path.Combine(repository.Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Stage(string relativePath, string text)
    {
        Write(relativePath, text);
        repository.Git("add", "--", relativePath);
    }

    // A PostToolUse payload of an Edit of `file` that wrote `lines`, shaped like the live capture of T4.6.
    private byte[] Edit(string file, params int[] lines)
    {
        var path = Path.Combine(repository.Root, file.Replace('/', Path.DirectorySeparatorChar));
        var payload = JsonNode.Parse(Encoding.UTF8.GetString(repository.Payload("PostToolUse")))!.AsObject();
        payload["tool_name"] = "Edit";
        payload["tool_input"] = new JsonObject { ["file_path"] = path, ["old_string"] = "x", ["new_string"] = "y", ["replace_all"] = false };
        var hunks = new List<JsonNode?>();
        foreach (var line in lines)
        {
            hunks.Add(new JsonObject
            {
                ["oldStart"] = line,
                ["oldLines"] = 1,
                ["newStart"] = line,
                ["newLines"] = 1,
                ["lines"] = new JsonArray("-old", "+new"),
            });
        }

        payload["tool_response"] = new JsonObject { ["filePath"] = path, ["structuredPatch"] = new JsonArray([.. hunks]), ["userModified"] = false };
        return Encoding.UTF8.GetBytes(payload.ToJsonString());
    }
}
