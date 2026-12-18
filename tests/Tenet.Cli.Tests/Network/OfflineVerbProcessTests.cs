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
/// The runtime half of the network test (SPEC.md §7.23; DECISIONS W4-f T4.14-1, T4.14-2; FR-19, R-SEC-14): the native AOT
/// <c>tenet</c> (<see cref="HookProcessExecutable"/>) runs every offline verb that exists, under
/// <c>strace -f -e trace=connect</c>, on one throw-away repository that has a transcript, a rule candidate, an approved
/// rule and a file that breaks it, so each verb does its real work: git, the bundled ast-grep and the editor run as child
/// processes and are traced too. Any connect to an IPv4 or IPv6 address fails the test. The static half is
/// <c>NetworkSourceTests</c> in Tenet.Core.Tests; the detector is proven by <see cref="ConnectTraceProcessTests"/>.
/// </summary>
/// <remarks>
/// Covered: <c>init</c>, <c>sync --history</c>, <c>review</c> (with a scripted <c>$EDITOR</c>), <c>check</c> and
/// <c>check --ci</c>, the Claude Code hooks (session-start, model-switch, post-tool-use, stop), the git hooks (pre-commit,
/// post-commit) and <c>doctor</c>. <c>rule export</c>, <c>rule import</c>, <c>fix</c> and <c>profiles --scorecard</c> are
/// added by T3.13, T4.15 and T5.6 (DECISIONS W4-f T4.14-2). <c>learning.auto</c> is off, so no hook starts
/// <c>tenet learn</c>, the one verb allowed to use the network (R-SEC-14).
/// </remarks>
[Trait("Category", NetworkProcessCollection.Category)]
[Collection(NetworkProcessCollection.Name)]
public sealed class OfflineVerbProcessTests : IDisposable
{
    private const string RuleId = "no-console";
    private const string HistorySession = "5f1d7c2a-0b3e-4a6f-9c8d-1e2f3a4b5c6d";

    private readonly CaptureRepository repository = CaptureRepository.Create("version: 1\nlearning:\n  auto: false\n");
    private readonly string scratch = Directory.CreateTempSubdirectory("tenet-tests-network-").FullName;
    private readonly List<string> connects = [];

    public OfflineVerbProcessTests() =>
        File.AppendAllText(Path.Combine(repository.Root, ".git", "config"), "[user]\n\tname = Ann Example\n");

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(scratch, recursive: true);
    }

    [Fact]
    public async Task FR19_TheOfflineVerbs_OpenNoInternetConnection()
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

        repository.WriteHistoryTranscript(HistorySession);
        var sync = Expect("sync --history", await Tenet("", "sync", "--history"), 0);
        Assert.Contains("1 transcript(s) imported", sync.Stdout, StringComparison.Ordinal);

        await AddCandidateAsync();
        var review = Expect("review", await Tenet("e\na\n", "review"), 0);
        Assert.True(File.Exists(editor + ".ran"), "review did not start the scripted editor\n" + review);
        Assert.True(File.Exists(Path.Combine(repository.Root, ".tenet", "rules", RuleId + ".yml")), "review did not approve the rule\n" + review);

        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        var app = Path.Combine(repository.Root, "src", "app.ts");
        File.WriteAllText(app, "console.log(1);\n");
        var check = Expect("check", await Tenet("", "check"), 0);
        Assert.Contains("[" + RuleId + "] src/app.ts:1", check.Stdout + check.Stderr, StringComparison.Ordinal);
        var ci = Expect("check --ci", await Tenet("", "check", "--all", "--ci", "--format", "json"), 0);
        Assert.Contains(RuleId, ci.Stdout, StringComparison.Ordinal);

        File.WriteAllText(repository.TranscriptPath, User("Log the total.", 1) + Write(app, "console.log(1);\n", 2));
        Expect("hook session-start", await Hook("session-start", repository.Payload("SessionStart", ",\"source\":\"startup\"")), 0);
        Expect("hook model-switch", await Hook("model-switch", repository.Payload("PostModelSwitch", ",\"to_model\":\"claude-opus-5-5\"")), 0);

        // T4.6 makes post-tool-use report the broken rule to the model with exit 2; until then it exits 0.
        Expect("hook post-tool-use", await Hook("post-tool-use", repository.Payload("PostToolUse", ",\"tool_name\":\"Write\"")), 0, 2);
        File.AppendAllText(repository.TranscriptPath, Reply("Done.", 3));
        Expect("hook stop", await Hook("stop", repository.Payload("Stop", ",\"stop_hook_active\":false")), 0);
        Assert.Equal(2L, await repository.ScalarAsync($"SELECT COUNT(*) FROM events WHERE session_id = '{CaptureRepository.SessionId}' AND kind IN ('user_msg', 'edit');"));

        repository.Git("add", "--", "src/app.ts");
        Expect("hook pre-commit", await Tenet("", "hook", "git", "pre-commit"), 0);

        // The hooks init installed would run tenet outside the trace, so this commit runs none.
        repository.Git("-c", "core.hooksPath=" + scratch, "commit", "--quiet", "-m", "log the total");
        Expect("hook post-commit", await Tenet("", "hook", "git", "post-commit"), 0);

        Expect("doctor", await Tenet("", "doctor"), 0, 1);
        Expect("doctor --format json", await Tenet("", "doctor", "--format", "json"), 0, 1);

        Assert.True(connects.Count == 0, "Internet connections were opened (R-SEC-14):\n" + string.Join('\n', connects));
    }

    // Every step must end as it would without the trace, so the verb really did its work; its connects are collected and
    // named by step.
    private TracedRun Expect(string step, TracedRun run, params int[] exitCodes)
    {
        connects.AddRange(run.InternetConnects.Select(line => step + ": " + line));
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

    // A words candidate with one example of each kind and readable evidence, as ReviewVerbTests seeds it.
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
            redactor.Redact("""{"pattern":"console.log($$$)"}"""),
            null,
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
