using Tenet.Agent.Learning;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Learn;

/// <summary>
/// <c>tenet learn --rule "&lt;statement&gt;" [--bad &lt;file&gt;] [--good &lt;file&gt;]</c> through the CLI's composition
/// root (SPEC.md §2, §7.17, §10 FR-22; DECISIONS P3-11, T3.11b): the options are checked, the run needs an interactive
/// terminal, the developer confirms or cancels the examples, and a confirmed rule becomes a candidate that is reviewed
/// and approved like a learned one. A scripted fake LLM (R-TEST-4) and the pinned ast-grep.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LearnRuleVerbTests : IDisposable
{
    private const string Statement = "Do not leave console.log calls in the code.";

    private const string C6Answer =
        "{\"Language\":\"typescript\",\"FilesGlobs\":[\"src/routes/**/*.ts\"],\"Invalid\":[\"console.log(1);\"],\"Valid\":[\"logger.info(1);\"]}";

    private const string C3Answer =
        "{\"Id\":\"no-console\",\"Summary\":\"No console.log in the code.\",\"Rationale\":\"Logs go through the logger.\","
        + "\"Language\":\"typescript\",\"FilesGlobs\":[\"src/routes/**/*.ts\"],\"Message\":\"Use the logger.\"}";

    private const string C4Answer = "{\"RuleObject\":\"pattern: console.log($$$)\"}";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly ScriptedLearnLlm llm = new();
    private readonly RecordingStarter starter = new();

    public LearnRuleVerbTests()
    {
        UserConfig(10);
        File.AppendAllText(Path.Combine(repository.Root, ".git", "config"), "[user]\n\tname = Ann Example\n");
    }

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // SPEC.md §10 FR-22: C6 writes examples, the run waits for the confirmation, and the confirmed rule becomes a candidate
    // that passed validation and the backtest; it is approved through tenet review like a learned rule, and nothing is
    // enforced before that.
    [Fact]
    public async Task FR22_AConfirmedRule_BecomesACandidate_ThatIsApprovedThroughReview()
    {
        llm.Reply(C6Answer).Reply(C3Answer).Reply(C4Answer);

        var (exitCode, stdout, stderr) = Learn("c\n", interactive: true, "--rule", Statement);

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Contains("invalid (breaks the rule) example 1 (written by the model):\n  console.log(1);\n", stdout, StringComparison.Ordinal);
        Assert.Contains("tenet: learn --rule: candidate 1 (no-console) stored; review it with tenet review.\n", stdout, StringComparison.Ordinal);
        Assert.EndsWith("tenet: LLM usage: 3 call(s) made, 0 answered from the cache; tokens: 0 input, 0 cache read, 0 cache write, 0 output.\n", stdout, StringComparison.Ordinal);
        Assert.Equal("words", await repository.ScalarAsync("SELECT origin FROM rule_candidates WHERE id = 1;"));
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM leases;"));
        var rulePath = Path.Combine(repository.Root, ".tenet", "rules", "no-console.yml");
        Assert.False(File.Exists(rulePath));

        var reviewed = Run(["review"], "a\n", interactive: false);

        Assert.Equal(0, reviewed.ExitCode);
        Assert.Contains("from words", reviewed.Stdout, StringComparison.Ordinal);
        Assert.Contains("kind: words", File.ReadAllText(rulePath), StringComparison.Ordinal);
    }

    // SPEC.md §7.17 step 3: no candidate is stored before the confirmation; a cancel stores nothing and exits 0.
    [Theory]
    [InlineData("q\n")]
    [InlineData("")]
    public async Task FR22_ACancelledConfirmation_StoresNothing(string answers)
    {
        llm.Reply(C6Answer);

        var (exitCode, stdout, _) = Learn(answers, interactive: true, "--rule", Statement);

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet: learn --rule: cancelled; nothing stored.\ntenet: LLM usage: 1 call(s) made", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_candidates;"));
    }

    // SPEC.md §10 FR-22: without an interactive terminal the run is exit 2 before anything is opened or sent.
    [Fact]
    public void FR22_LearnRule_WithoutATerminal_IsExitTwo_AndSendsNothing()
    {
        var (exitCode, stdout, stderr) = Learn("c\n", interactive: false, "--rule", Statement);

        Assert.Equal(
            (2, "", "tenet: learn --rule needs an interactive terminal, because you confirm the examples there; nothing was sent.\n"),
            (exitCode, stdout, stderr));
        Assert.False(llm.Created);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // SPEC.md §10 FR-22: an example file over the line cap is refused (exit 2) before any LLM call.
    [Fact]
    public void FR22_AnExampleFileOverTheLineCap_IsExitTwo()
    {
        var bad = Path.Combine(repository.Root, "bad.ts");
        File.WriteAllText(bad, string.Concat(Enumerable.Repeat("console.log(1);\n", 500)));

        var (exitCode, _, stderr) = Learn("c\n", interactive: true, "--rule", Statement, "--bad", bad);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: learn --rule: the --bad file must be a snippet", stderr, StringComparison.Ordinal);
        Assert.False(llm.Created);
    }

    // DECISIONS P3-11 (l): provider none is learning off, before the database is opened.
    [Fact]
    public void FR22_LearnRule_WithProviderNone_IsLearningOff()
    {
        File.WriteAllText(Path.Combine(configFolder, "tenet", "config.yml"), "version: 1\nllm:\n  provider: none\n");

        var (exitCode, stdout, _) = Learn("c\n", interactive: true, "--rule", Statement);

        Assert.Equal((0, LearnMessages.LearningOff + "\n"), (exitCode, stdout));
        Assert.False(llm.Created);
    }

    // DECISIONS P3-11 (c): the call budget used up after C6 stops cleanly, exit 0, nothing stored.
    [Fact]
    public async Task FR22_AUsedUpBudget_StoresNothing_AndExitsZero()
    {
        UserConfig(1);
        llm.Reply(C6Answer);

        var (exitCode, stdout, _) = Learn("c\n", interactive: true, "--rule", Statement);

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet: learn --rule: the LLM call budget was used up; nothing stored.\n", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_candidates;"));
    }

    // DECISIONS P3-11 (l): the repository is found first.
    [Fact]
    public void FR22_LearnRule_OutsideATenetRepository_IsExitTwo()
    {
        using var bare = CaptureRepository.Create(config: null);

        var (exitCode, _, stderr) = Run(["learn", "--rule", "Use const."], "c\n", interactive: true, bare.Root);

        Assert.Equal(2, exitCode);
        Assert.Contains("no Tenet repository here", stderr, StringComparison.Ordinal);
        Assert.False(llm.Created);
    }

    public static TheoryData<string[], string> UsageErrors() => new()
    {
        { new[] { "--bad", "bad.ts" }, "--bad and --good need --rule." },
        { new[] { "--good", "good.ts" }, "--bad and --good need --rule." },
        { new[] { "--rule", "Use const.", "--detach" }, "--rule cannot be combined with --detach." },
        { new[] { "--rule", "Use const.", "--bad", "a.ts", "--bad", "b.ts" }, "--bad" },
        { new[] { "--rule", "Use const.", "--good", "a.ts", "--good", "b.ts" }, "--good" },
    };

    // SPEC.md §7.17 step 1, DECISIONS P3-11 (j): --bad or --good without --rule, --rule with --detach, and an example
    // option given twice are usage errors (exit 2) that name the option; nothing is started or sent.
    [Theory]
    [MemberData(nameof(UsageErrors))]
    public void FR22_LearnRule_UsageErrors_AreExitTwo(string[] options, string message)
    {
        var (exitCode, _, stderr) = Learn("c\n", interactive: true, options);

        Assert.Equal(2, exitCode);
        Assert.Contains(message, stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("Unrecognized", stderr, StringComparison.Ordinal);
        Assert.Empty(starter.Calls);
        Assert.False(llm.Created);
    }

    private void UserConfig(int callBudget)
    {
        var folder = Directory.CreateDirectory(Path.Combine(configFolder, "tenet")).FullName;
        File.WriteAllText(
            Path.Combine(folder, "config.yml"),
            $"version: 1\nllm:\n  provider: ollama\n  small_model: small-model\n  strong_model: strong-model\n  call_budget: {callBudget}\n");
    }

    private (int ExitCode, string Stdout, string Stderr) Learn(string answers, bool interactive, params string[] options) =>
        Run(["learn", .. options], answers, interactive);

    private (int ExitCode, string Stdout, string Stderr) Run(string[] args, string answers, bool interactive, string? workingDirectory = null)
    {
        using var stdin = new StringReader(answers);
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory ?? repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            AstGrep = DoctorRun.PinnedAstGrep,
            Input = stdin,
            IsInteractive = interactive,
        };
        var exitCode = CompositionRoot.Run(args, environment, llm, starter);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
