using System.Text.RegularExpressions;
using Tenet.Cli.Tests.Capture;
using Tenet.Core.Backtests;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using static Tenet.Cli.Tests.Capture.SyntheticTranscript;

namespace Tenet.Cli.Tests.Network;

/// <summary>
/// The runtime half of the network test (SPEC.md §7.23; DECISIONS W4-f T4.14-1 … T4.14-7, T4.7-11; FR-19, R-SEC-14): the native
/// AOT <c>tenet</c> (<see cref="HookProcessExecutable"/>) runs every offline verb that exists under <see cref="ConnectTrace"/>
/// (strace on connect, sendto, sendmsg, sendmmsg and io_uring_setup), on one throw-away repository that has a transcript,
/// a rule candidate, an approved rule and a file that breaks it, so each verb does its real work: git, the bundled
/// ast-grep and the editor run as child processes and are traced too. Each step is checked by its exit code and by one
/// effect it must have had (a row, a file, its output), so a verb that stopped early cannot pass. Any network use fails
/// the test. The static half is <c>NetworkSourceTests</c> in Tenet.Core.Tests; the detector is proven by
/// <see cref="ConnectTraceProcessTests"/>.
/// </summary>
/// <remarks>
/// Covered: <c>init</c>, <c>sync --history</c>, <c>review</c> (with a scripted <c>$EDITOR</c>), <c>check</c> and
/// <c>check --ci</c>, the Claude Code hooks (session-start, model-switch, pre-tool-use, post-tool-use, stop), the git
/// hooks (pre-commit, post-commit), <c>doctor</c>, <c>backtest</c>, <c>rule test</c>, <c>fix</c>, <c>rule export</c>,
/// <c>rule import</c>, <c>profiles</c>, <c>profiles --scorecard</c>, <c>wrong</c>, <c>rule mode</c>, plain <c>sync</c>
/// and, last, <c>uninstall</c>. T5.4 adds <c>handoff</c> (DECISIONS T4.14-7). <c>learning.auto</c> is off, so no hook starts
/// <c>tenet learn</c>, the one verb allowed to use the network (R-SEC-14).
/// </remarks>
[Trait("Category", NetworkProcessCollection.Category)]
[Collection(NetworkProcessCollection.Name)]
public sealed class OfflineVerbProcessTests : IDisposable
{
    private const string RuleId = "no-console";
    private const string Violation = "[" + RuleId + "] src/app.ts:1";
    private const string HistorySession = "5f1d7c2a-0b3e-4a6f-9c8d-1e2f3a4b5c6d";

    private readonly CaptureRepository repository = CaptureRepository.Create("version: 1\nlearning:\n  auto: false\n");
    private readonly string scratch = Directory.CreateTempSubdirectory("tenet-tests-network-").FullName;
    private readonly List<string> networkUses = [];

    public OfflineVerbProcessTests() =>
        File.AppendAllText(Path.Combine(repository.Root, ".git", "config"), "[user]\n\tname = Ann Example\n");

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(scratch, recursive: true);
    }

    [Fact]
    public async Task FR19_TheOfflineVerbs_UseNoNetwork()
    {
        var tenet = HookProcessExecutable.FullPath();
        var strace = ConnectTrace.Strace();
        var editor = ScriptedEditor();
        var environment = new Dictionary<string, string>
        {
            ["CLAUDE_CONFIG_DIR"] = repository.ClaudeFolder,
            ["EDITOR"] = editor,
        };

        Task<TracedRun> Tenet(string input, params string[] arguments) =>
            ConnectTrace.RunAsync(strace, tenet, arguments, repository.Root, input, environment);

        Task<TracedRun> Hook(string hookEvent, byte[] payload) =>
            Tenet(System.Text.Encoding.UTF8.GetString(payload), "hook", "claude-code", hookEvent);

        // The first start of a freshly published executable reads it from disk; this call, outside any repository, pays
        // for it, so the hooks below keep within their budget.
        Expect("warm-up", await ConnectTrace.RunAsync(strace, tenet, ["hook", "git", "post-commit"], scratch), 0);

        Expect("init", await Tenet("", "init"), 0);
        Assert.True(File.Exists(GitHook("pre-commit")), "init did not install the git hooks");

        repository.WriteHistoryTranscript(HistorySession);
        var sync = Expect("sync --history", await Tenet("", "sync", "--history"), 0);
        Assert.Contains("1 transcript(s) imported", sync.Stdout, StringComparison.Ordinal);

        await AddCandidateAsync();
        var review = Expect("review", await Tenet("e\na\n", "review"), 0);
        Assert.True(File.Exists(editor + ".ran"), "review did not start the scripted editor\n" + review);
        Assert.True(File.Exists(RuleFile), "review did not approve the rule\n" + review);

        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        var app = Path.Combine(repository.Root, "src", "app.ts");
        File.WriteAllText(app, "console.log(1);\n");
        var check = Expect("check", await Tenet("", "check"), 0);
        Assert.Contains(Violation, check.Stdout + check.Stderr, StringComparison.Ordinal);
        var ci = Expect("check --ci", await Tenet("", "check", "--all", "--ci", "--format", "json"), 0);
        Assert.Contains(RuleId, ci.Stdout, StringComparison.Ordinal);

        // Each hook leaves its mark in the database: session-start registers the session with the transcript's model,
        // model-switch stores the model it switched to, post-tool-use stores the edit, and stop ends the session. Every hook
        // reads the transcript's new lines, so the edit is written only just before post-tool-use, and counted before stop.
        File.WriteAllText(repository.TranscriptPath, User("Log the total.", 1) + Reply("I will log it.", 2));
        var sessionStart = Expect("hook session-start", await Hook("session-start", repository.Payload("SessionStart", ",\"source\":\"startup\"")), 0);
        Effect(Equals(SyntheticTranscript.Model, await SessionModelAsync()), "session-start registered the session with the transcript's model", sessionStart);
        var modelSwitch = Expect("hook model-switch", await Hook("model-switch", repository.Payload("PostModelSwitch", ",\"to_model\":\"claude-opus-5-5\"")), 0);
        Effect(Equals("claude-opus-5-5", await SessionModelAsync()), "model-switch stored the new model", modelSwitch);

        // The recorded call of `git commit --no-verify`: the bypass guard denies it, with exit 0 (SPEC.md §3.2, §7.16).
        var preToolUse = Expect("hook pre-tool-use", await Hook("pre-tool-use", repository.FixturePayload("PreToolUse.json")), 0);
        Effect(
            preToolUse.Stdout.Contains("\"permissionDecision\":\"deny\"", StringComparison.Ordinal)
                && preToolUse.Stdout.Contains("do not skip hooks", StringComparison.Ordinal),
            "pre-tool-use denied the command that skips hooks",
            preToolUse);

        // Capture runs after the check, when enough of the hook's time is left (SPEC.md §3.3). No rule covers this file, so
        // no check engine starts and the edit must be stored by this call.
        var guide = Path.Combine(repository.Root, "guide.txt");
        File.WriteAllText(guide, "guide\n");
        File.AppendAllText(repository.TranscriptPath, Write(guide, "guide\n", 3));
        var capture = Expect("hook post-tool-use (capture)", await Hook("post-tool-use", WritePayload(guide, "guide\n")), 0);
        Effect(Equals(2L, await MessageAndEditCountAsync()), "post-tool-use stored the edit", capture);

        // The broken rule goes to the model with exit 2 (SPEC.md §4.2); an edit this call had no time to store is for stop.
        File.AppendAllText(repository.TranscriptPath, Write(app, "console.log(1);\n", 4));
        var postToolUse = Expect("hook post-tool-use", await Hook("post-tool-use", WritePayload(app, "console.log(1);\n")), 2);
        Effect(postToolUse.Stderr.Contains(Violation, StringComparison.Ordinal), "post-tool-use named the broken rule", postToolUse);
        File.AppendAllText(repository.TranscriptPath, Reply("Done.", 5));
        var stop = Expect("hook stop", await Hook("stop", repository.Payload("Stop", ",\"stop_hook_active\":false")), 0);
        Effect(Equals(3L, await MessageAndEditCountAsync()), "stop left the user message and both edits stored, each once", stop);
        Effect(
            Equals("ended", await repository.ScalarAsync($"SELECT status FROM sessions WHERE id = '{CaptureRepository.SessionId}';")),
            "stop ended the session",
            stop);

        // The rule is in warn mode, so pre-commit shows the violation and lets the commit go on (SPEC.md §4.2).
        repository.Git("add", "--", "src/app.ts");
        var preCommit = Expect("hook pre-commit", await Tenet("", "hook", "git", "pre-commit"), 0);
        Effect(preCommit.Stderr.Contains(Violation, StringComparison.Ordinal), "pre-commit named the broken rule", preCommit);

        var logged = CommitWithoutHooks("src/app.ts", "log the total");
        Assert.Equal(0L, await CommitCountAsync(logged));
        var postCommit = Expect("hook post-commit", await Tenet("", "hook", "git", "post-commit"), 0);
        Effect(Equals(1L, await CommitCountAsync(logged)), "post-commit recorded the commit", postCommit);

        var doctor = Expect("doctor", await Tenet("", "doctor"), 0, 1);
        Effect(Regex.IsMatch(doctor.Stdout, @"(?m)^ok\s+rule-tests: "), "doctor ran the rule tests and they passed", doctor);
        var doctorJson = Expect("doctor --format json", await Tenet("", "doctor", "--format", "json"), 0, 1);
        Effect(doctorJson.Stdout.Contains("\"rule-tests\"", StringComparison.Ordinal), "doctor --format json named the rule-tests check", doctorJson);

        var backtest = Expect("backtest", await Tenet("", "backtest", RuleId), 0);
        Effect(backtest.Stdout.Contains("src/app.ts:1", StringComparison.Ordinal), "backtest reported the current hit", backtest);

        var ruleTest = Expect("rule test", await Tenet("", "rule", "test", RuleId), 0);
        Effect(ruleTest.Stdout.Contains("1 passed, 0 failed", StringComparison.Ordinal), "rule test ran the rule's test file", ruleTest);

        // app.ts is committed, so the new file has the only changed lines, and app.ts keeps the hit used above and below.
        var total = Path.Combine(repository.Root, "src", "total.ts");
        File.WriteAllText(total, "console.log(2);\n");
        var fix = Expect("fix", await Tenet("", "fix"), 0);
        Effect(Equals("logger.info(2);\n", File.ReadAllText(total)), "fix wrote the rule's fix to the changed file", fix);
        Effect(Equals("console.log(1);\n", File.ReadAllText(app)), "fix left the unchanged file alone", fix);

        var pack = Path.Combine(scratch, "acme-rules.yml");
        var export = Expect("rule export", await Tenet("", "rule", "export", RuleId, "--out", pack), 0);
        Effect(File.Exists(pack) && File.ReadAllText(pack).Contains("id: " + RuleId, StringComparison.Ordinal), "rule export wrote the rule to the pack", export);
        var import = Expect("rule import", await Tenet("", "rule", "import", pack), 0);
        Effect(
            Equals(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_candidates WHERE origin = 'imported' AND status = 'proposed' AND source_pack = 'acme-rules' AND source_rule = '" + RuleId + "';")),
            "rule import stored a proposed candidate",
            import);
        Effect(
            Directory.GetFiles(Path.GetDirectoryName(RuleFile)!, "*.yml").SequenceEqual([RuleFile]),
            "rule import wrote no rule file",
            import);

        // Before wrong: a false-alarm mark takes the break out of the profile (SPEC.md §7.9).
        var profiles = Expect("profiles", await Tenet("", "profiles"), 0);
        Effect(Regex.IsMatch(profiles.Stdout, @"(?m)^claude-\S+\r?\n  " + RuleId + @"  breaks 1  fixes 0  last "), "profiles printed the rule's row under the model", profiles);

        // One break too: the one post-tool-use recorded, as the rows of check and pre-commit do not count (T5.6-b1).
        var scorecard = Expect("profiles --scorecard", await Tenet("", "profiles", "--scorecard"), 0);
        Effect(
            Regex.IsMatch(scorecard.Stdout, @"(?m)^all rules\r?\n(?:  .*\n)*?  claude-\S+  edits \d+  breaks 1  not enough data\r?$"),
            "profiles --scorecard printed the model's total with the hook's break",
            scorecard);

        // The violation plain `check` recorded above (the rule starts in warn mode), marked a false alarm.
        var violation = await repository.ScalarAsync($"SELECT id FROM violations WHERE rule_id = '{RuleId}' AND source = 'check' AND mode = 'warn' AND status = 'open';");
        var id = Convert.ToString(Assert.IsType<long>(violation), System.Globalization.CultureInfo.InvariantCulture);
        var wrong = Expect("wrong", await Tenet("", "wrong", id, "--reason", "mismatch"), 0);
        Effect(Equals("wrong", await repository.ScalarAsync($"SELECT status FROM violations WHERE id = {id};")), "wrong marked the violation", wrong);

        Assert.DoesNotContain("mode: block", File.ReadAllText(RuleFile), StringComparison.Ordinal);
        var ruleMode = Expect("rule mode", await Tenet("", "rule", "mode", RuleId, "block"), 0);
        Effect(File.ReadAllText(RuleFile).Contains("mode: block", StringComparison.Ordinal), "rule mode wrote the mode to the rule file", ruleMode);

        // A commit no hook recorded, which plain sync records.
        File.WriteAllText(Path.Combine(repository.Root, "NOTES.md"), "notes\n");
        var unrecorded = CommitWithoutHooks("NOTES.md", "add notes");
        Assert.Equal(0L, await CommitCountAsync(unrecorded));
        var plainSync = Expect("sync", await Tenet("", "sync"), 0);
        Effect(Equals(1L, await CommitCountAsync(unrecorded)), "sync recorded the commit", plainSync);

        // Last, as it takes the hooks away.
        var uninstall = Expect("uninstall", await Tenet("", "uninstall"), 0);
        Effect(!File.Exists(GitHook("pre-commit")) && !File.Exists(GitHook("post-commit")), "uninstall removed the git hooks", uninstall);

        Assert.True(networkUses.Count == 0, "The network was used (R-SEC-14):\n" + string.Join('\n', networkUses));
    }

    private string RuleFile => Path.Combine(repository.Root, ".tenet", "rules", RuleId + ".yml");

    private string GitHook(string name) => Path.Combine(repository.Root, ".git", "hooks", name);

    // The recorded payload of a Write that created a file, moved to `file`: the check needs the edited file.
    private byte[] WritePayload(string file, string content) => repository.FixturePayload("PostToolUse.json", payload =>
    {
        payload["tool_input"]!["file_path"] = file;
        payload["tool_input"]!["content"] = content;
        payload["tool_response"]!["filePath"] = file;
        payload["tool_response"]!["content"] = content;
    });

    private Task<object?> SessionModelAsync() =>
        repository.ScalarAsync($"SELECT model FROM sessions WHERE id = '{CaptureRepository.SessionId}';");

    private Task<object?> MessageAndEditCountAsync() =>
        repository.ScalarAsync($"SELECT COUNT(*) FROM events WHERE session_id = '{CaptureRepository.SessionId}' AND kind IN ('user_msg', 'edit');");

    private Task<object?> CommitCountAsync(string sha) => repository.ScalarAsync($"SELECT COUNT(*) FROM commits WHERE sha = '{sha}';");

    // Commits a file with no hook: the hooks init installed would run tenet outside the trace. Returns the new sha.
    private string CommitWithoutHooks(string relativePath, string message)
    {
        repository.Git("add", "--", relativePath);
        repository.Git("-c", "core.hooksPath=" + scratch, "commit", "--quiet", "-m", message);
        return repository.Git("rev-parse", "HEAD").Trim();
    }

    // A step's effect: what the verb should have done, with its run to show when it did not.
    private static void Effect(bool held, string effect, TracedRun run) => Assert.True(held, "Expected: " + effect + "\n" + run);

    // Every step must end as it would without the trace, so the verb really did its work; its network uses are collected and
    // named by step.
    private TracedRun Expect(string step, TracedRun run, params int[] exitCodes)
    {
        networkUses.AddRange(run.NetworkUses.Select(line => step + ": " + line));
        Assert.True(exitCodes.Contains(run.ExitCode), $"tenet {step}\n{run}");
        return run;
    }

    // $EDITOR for review's `e`: a script that leaves the text as it is and leaves a mark that it ran.
    private string ScriptedEditor()
    {
        var path = Path.Combine(scratch, "editor.sh");
        File.WriteAllText(path, "#!/bin/sh\n: > \"$0.ran\"\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    // A words candidate with a fix, one example of each kind and readable evidence, as ReviewVerbTests seeds it.
    private async Task AddCandidateAsync()
    {
        var connections = repository.Connections;
        Assert.True((await new MigrationRunner(connections, new SystemClock(), TenetMigrations.CreateReader().Read()).MigrateAsync(Token)).IsSuccess);
        var redactor = Redactor.Create([]).Value;
        var rule = new NewCandidateRule(
            RuleId,
            redactor.Redact("No console.log in src."),
            redactor.Redact("Logs go through the logger."),
            "typescript",
            [redactor.Redact("src/**/*.ts")],
            redactor.Redact("""{"pattern":"console.log($$$ARGS)"}"""),
            redactor.Redact("logger.info($$$ARGS)"),
            null,
            redactor.Redact("Use the logger."));
        var evidence = BacktestEvidenceJson.Serialize(BacktestEvidence.Create(new BacktestWindow(3, 500, false, 0, 0), [], []), redactor);
        var added = await new SqliteRuleCandidateStore(connections).AddAsync(
            NewRuleCandidate.Words(
                rule,
                [
                    new NewCandidateExample(CandidateExampleKind.Invalid, redactor.Redact("console.log(1);"), CandidateExampleSource.Developer),
                    new NewCandidateExample(CandidateExampleKind.Valid, redactor.Redact("logger.info(1);"), CandidateExampleSource.Llm),
                ],
                evidence),
            Token);
        Assert.True(added.IsSuccess, "the candidate was not added");
    }
}
