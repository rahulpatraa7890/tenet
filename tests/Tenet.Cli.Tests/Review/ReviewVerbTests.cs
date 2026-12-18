using Tenet.Checks.AstGrep;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Backtests;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Review;

/// <summary>
/// <c>tenet review</c> through the CLI's composition root (SPEC.md §2, §7.7; DECISIONS P3-9), on a real repository and
/// database with the pinned ast-grep: approve, reject, skip and quit, and one test per exit code. EDITOR is a fake
/// environment variable, so no test starts a real editor (R-TEST-4).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReviewVerbTests : IDisposable
{
    private const string RuleId = "no-console";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly FakeVariables variables = new();

    public ReviewVerbTests() =>
        File.AppendAllText(Path.Combine(repository.Root, ".git", "config"), "[user]\n\tname = Ann Example\n");

    private static CancellationToken Token => CaptureRepository.Token;

    private string RulePath => Path.Combine(repository.Root, ".tenet", "rules", RuleId + ".yml");

    private string TestPath => Path.Combine(repository.Root, ".tenet", "rules", "tests", RuleId + ".test.yml");

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // FR-9, FR-18: `a` writes the rule file in the initial mode with approved_by and its test file, and approves it.
    [Fact]
    public async Task FR09_Approve_WritesTheRuleFileAndItsTestFile_AndApprovesTheCandidate()
    {
        var id = await AddCandidateAsync();

        var (exitCode, stdout, stderr) = Review("a\n");

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Contains("--- rule candidate", stdout, StringComparison.Ordinal);
        Assert.Contains("approved: wrote .tenet/rules/no-console.yml", stdout, StringComparison.Ordinal);
        var rule = File.ReadAllText(RulePath);
        Assert.Contains("mode: warn", rule, StringComparison.Ordinal);
        Assert.Contains("approved_by: Ann Example", rule, StringComparison.Ordinal);
        Assert.Contains("kind: words", rule, StringComparison.Ordinal);
        Assert.Contains("console.log(1);", File.ReadAllText(TestPath), StringComparison.Ordinal);
        Assert.Equal(RuleCandidateStatus.Approved, await StatusAsync(id));
        Assert.Equal([RuleId], await new SqliteRuleIndex(repository.Connections).ListAsync(Token) is { IsSuccess: true } listed
            ? listed.Value.Select(entry => entry.Id).ToList()
            : []);
    }

    // DECISIONS P3-9 (i): `r` rejects and writes no file.
    [Fact]
    public async Task FR09_Reject_RejectsTheCandidate_AndWritesNoFile()
    {
        var id = await AddCandidateAsync();

        var (exitCode, stdout, _) = Review("r\n");

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet review: rejected.", stdout, StringComparison.Ordinal);
        Assert.False(File.Exists(RulePath));
        Assert.Equal(RuleCandidateStatus.Rejected, await StatusAsync(id));
    }

    // Hard rule 12: nothing is approved without `a`. The end of input is quit, exit 0; another answer asks again.
    [Theory]
    [InlineData("")]
    [InlineData("x\nyes\n")]
    [InlineData("s\n")]
    [InlineData("q\n")]
    public async Task FR09_WithoutAnA_NothingIsApproved_AndTheExitCodeIsZero(string input)
    {
        var id = await AddCandidateAsync();

        var (exitCode, stdout, _) = Review(input);

        Assert.Equal(0, exitCode);
        Assert.False(File.Exists(RulePath));
        Assert.Equal(RuleCandidateStatus.Proposed, await StatusAsync(id));
        Assert.Contains("[a]pprove, [e]dit, [r]eject, [s]kip, [q]uit? ", stdout, StringComparison.Ordinal);
    }

    // `x` and `yes` are not answers: the prompt is shown again for each.
    [Fact]
    public async Task FR09_AnUnknownAnswer_AsksAgain()
    {
        await AddCandidateAsync();

        var (_, stdout, _) = Review("x\nyes\nq\n");

        Assert.Equal(3, stdout.Split("[a]pprove", StringSplitOptions.None).Length - 1);
    }

    // DECISIONS P3-9 (b): EDITOR unset makes edit unavailable with a message; the session goes on.
    [Fact]
    public async Task FR09_EditWithoutEditor_SaysSo_AndChangesNothing()
    {
        var id = await AddCandidateAsync();

        var (exitCode, stdout, _) = Review("e\nq\n");

        Assert.Equal(0, exitCode);
        Assert.Contains("set the EDITOR environment variable", stdout, StringComparison.Ordinal);
        Assert.Equal(RuleCandidateStatus.Proposed, await StatusAsync(id));
    }

    // A refused approval is printed and the session still ends with exit 0.
    [Fact]
    public async Task FR09_ARefusedApproval_IsPrinted_AndTheExitCodeIsZero()
    {
        await AddCandidateAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(RulePath)!);
        File.WriteAllText(RulePath, "not a rule\n");

        var (exitCode, stdout, _) = Review("a\nq\n");

        Assert.Equal(0, exitCode);
        Assert.Contains("already exists and is never overwritten", stdout, StringComparison.Ordinal);
        Assert.Equal("not a rule\n", File.ReadAllText(RulePath));
    }

    // DECISIONS P3-9 (x), (y): a rule test file of the id, in another letter case, also refuses approval and is kept.
    [Fact]
    public async Task FR09_ATestFileOfTheIdInAnotherLetterCase_RefusesApproval_AndIsKept()
    {
        await AddCandidateAsync();
        var testFile = Path.Combine(Path.GetDirectoryName(RulePath)!, "tests", "NO-CONSOLE.test.yml");
        Directory.CreateDirectory(Path.GetDirectoryName(testFile)!);
        File.WriteAllText(testFile, "kept\n");

        var (exitCode, stdout, _) = Review("a\nq\n");

        Assert.Equal(0, exitCode);
        Assert.Contains(".tenet/rules/tests/no-console.test.yml already exists and is never overwritten", stdout, StringComparison.Ordinal);
        Assert.Equal("kept\n", File.ReadAllText(testFile));
        Assert.False(File.Exists(RulePath));
    }

    [Fact]
    public void FR09_NoCandidate_ExitsZero()
    {
        var (exitCode, stdout, _) = Review(string.Empty);

        Assert.Equal((0, "tenet review: no rule candidate is waiting for review.\n"), (exitCode, stdout));
    }

    [Fact]
    public void FR09_NoTenetFolder_ExitsTwo()
    {
        using var plain = CaptureRepository.Create(config: null);

        Assert.Equal(2, Run(plain.Root, string.Empty).ExitCode);
    }

    [Fact]
    public void FR09_AnInvalidConfig_ExitsTwo()
    {
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), "version: 1\nrules:\n  initial_mode: loud\n");

        var (exitCode, _, stderr) = Review(string.Empty);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: review stopped: ", stderr, StringComparison.Ordinal);
    }

    // DECISIONS P3-9 (r): a check engine failure (here ast-grep is missing) stops the session with exit 3.
    [Fact]
    public async Task FR09_ACheckEngineFailure_ExitsThree()
    {
        await AddCandidateAsync();
        var missing = Path.Combine(configFolder, "no-ast-grep");

        var (exitCode, _, stderr) = Run(repository.Root, "a\n", new AstGrepPaths(missing, missing));

        Assert.Equal(3, exitCode);
        Assert.StartsWith("tenet: review stopped: ", stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(RulePath));
    }

    private (int ExitCode, string Stdout, string Stderr) Review(string input) => Run(repository.Root, input);

    private (int ExitCode, string Stdout, string Stderr) Run(string workingDirectory, string input, AstGrepPaths? astGrep = null)
    {
        using var stdin = new StringReader(input);
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            AstGrep = astGrep ?? DoctorRun.PinnedAstGrep,
            Input = stdin,
            Variables = variables,
        };
        var exitCode = CompositionRoot.Run(["review"], environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    // A words candidate with one example of each kind and readable evidence, in a migrated database.
    private async Task<long> AddCandidateAsync()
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
        return added.Value!.Value;
    }

    private async Task<RuleCandidateStatus> StatusAsync(long id) =>
        (await new SqliteRuleCandidateStore(repository.Connections).GetAsync(id, Token)).Value!.Status;

    private sealed class FakeVariables : IEnvironmentVariables
    {
        public string? Get(string name) => null;
    }
}
