using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Checks.FailureMessages;
using Tenet.Checks.RuleFiles;
using Tenet.Checks.Runs;
using Tenet.Checks.Targets;
using Tenet.Cli.Check;
using Tenet.Cli.Init;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Cli.Tests.Init;
using Tenet.Cli.Tests.RuleFiles;
using Tenet.Core.Capture;
using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Check;

/// <summary>
/// <c>tenet check</c> through the CLI's composition root with real git and the pinned ast-grep (SPEC.md §2, §4, §7.8;
/// FR-10; DECISIONS W4-d T4.5, W4-f T4.5-1 … T4.5-3): each mode, <c>--files</c>, <c>--ci</c>, and one test per exit code.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CheckVerbTests : IDisposable
{
    private const string Message = "Database access belongs in src/repositories/.";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;

    private readonly List<string> links = [];

    public CheckVerbTests() => WriteRule("no-db", "warn");

    public void Dispose()
    {
        // A link goes first, so deleting the repository never walks into its target.
        foreach (var link in links)
        {
            Directory.Delete(link);
        }

        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    [Fact]
    public void FR10_NothingBroken_PrintsNothing_ExitZero()
    {
        Write("src/routes/a.ts", "ok();\n");

        Assert.Equal((0, "", ""), Check());
    }

    // An untracked file is wholly changed (W4-d T4.5 (3)); a warn violation is printed and does not fail the check.
    [Fact]
    public void FR10_AWarnViolationInAnUntrackedFile_IsPrinted_ExitZero()
    {
        Write("src/routes/a.ts", "ok();\ndb.query(1);\n");

        var (exitCode, stdout, stderr) = Check();

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("src/routes/a.ts:2", stdout, StringComparison.Ordinal);
        Assert.Contains(Message, stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void FR10_ABlockViolation_ExitOne()
    {
        WriteRule("no-db", "block");
        Write("src/routes/a.ts", "db.query(1);\n");

        var (exitCode, stdout, _) = Check();

        Assert.Equal(1, exitCode);
        Assert.Contains("src/routes/a.ts:1", stdout, StringComparison.Ordinal);
    }

    // --changed: only the lines changed against HEAD count; an old violation in the same file is not reported.
    [Fact]
    public void FR10_Changed_ReportsOnlyTheChangedLines()
    {
        Commit("src/routes/a.ts", "db.old(1);\n");
        Write("src/routes/a.ts", "db.old(1);\ndb.query(2);\n");

        var (exitCode, stdout, stderr) = Check("--changed", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"line\": 2", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("\"line\": 1", stdout, StringComparison.Ordinal);
    }

    // checks.changed_lines_only: false makes every line of a changed file count (SPEC.md §5.2).
    [Fact]
    public void FR10_ChangedLinesOnlyFalse_ReportsEveryLineOfAChangedFile()
    {
        Write(".tenet/config.yml", "version: 1\nchecks:\n  changed_lines_only: false\n");
        Commit("src/routes/a.ts", "db.old(1);\n");
        Write("src/routes/a.ts", "db.old(1);\ndb.query(2);\n");

        var (_, stdout, _) = Check("--format", "json");

        Assert.Contains("\"line\": 1", stdout, StringComparison.Ordinal);
        Assert.Contains("\"line\": 2", stdout, StringComparison.Ordinal);
    }

    // --staged checks what the next commit would hold: a staged violation counts even when the working tree removed it.
    [Fact]
    public void FR10_Staged_ChecksTheStagedContent_NotTheWorkingTree()
    {
        Commit("src/routes/a.ts", "ok();\n");
        Write("src/routes/a.ts", "ok();\ndb.query(2);\n");
        repository.Git("add", "--", "src/routes/a.ts");
        Write("src/routes/a.ts", "ok();\nfine();\n");
        Write("src/routes/untracked.ts", "db.query(1);\n");

        var (exitCode, stdout, stderr) = Check("--staged", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"file\": \"src/routes/a.ts\"", stdout, StringComparison.Ordinal);
        Assert.Contains("\"line\": 2", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("untracked.ts", stdout, StringComparison.Ordinal);
    }

    // A staged file whose working-tree copy was deleted is still in the next commit: it is checked from the index (T4.5-a5).
    [Fact]
    public void FR10_Staged_AStagedFileDeletedFromTheWorkingTree_IsCheckedFromTheIndex()
    {
        Write("src/routes/a.ts", "db.query(1);\n");
        repository.Git("add", "--", "src/routes/a.ts");
        File.Delete(Path.Combine(repository.Root, "src", "routes", "a.ts"));

        var (exitCode, stdout, stderr) = Check("--staged", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"file\": \"src/routes/a.ts\"", stdout, StringComparison.Ordinal);
    }

    // SPEC.md §7.8 Details, §7.12: rule health is evaluated after a plain check for the rules it ran; a demotion is announced
    // on stderr, so stdout (text, JSON) stays the report (DECISIONS T4.5-a6).
    [Fact]
    public void FR17_APlainCheck_EvaluatesRuleHealth_AndAnnouncesADemotion()
    {
        Write(".tenet/config.yml", "version: 1\nrules:\n  health_min_sample: 1\n  max_false_alarm_rate: 0.10\n");
        Write("src/routes/a.ts", "db.query(1);\n// tenet-ignore: no-db reviewed\ndb.query(2);\n");

        var (exitCode, stdout, stderr) = Check("--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("tenet: rule no-db demoted locally to shadow (false alarms 1/2); see tenet review", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("demoted", stdout, StringComparison.Ordinal);
    }

    // CI always uses the mode in the rule file: no health evaluation, no demotion (SPEC.md §7.8, §7.12).
    [Fact]
    public void FR17_ACiCheck_NeverEvaluatesRuleHealth()
    {
        Write(".tenet/config.yml", "version: 1\nrules:\n  health_min_sample: 1\n  max_false_alarm_rate: 0.10\n");
        WriteRuleTests("no-db");
        Commit("src/routes/a.ts", "db.query(1);\n// tenet-ignore: no-db reviewed\ndb.query(2);\n");

        var (exitCode, stdout, stderr) = Check("--ci");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.DoesNotContain("demoted", stderr, StringComparison.Ordinal);
        Assert.Contains("src/routes/a.ts:1", stdout, StringComparison.Ordinal);
    }

    // DECISIONS T4.5-a6 (review R3): a failure of the health step after a plain check is only a note on stderr, escaped for
    // the terminal (R-SEC-9), and the check's exit code stays 0, as after tenet wrong (T4.10-r3). The real check objects run
    // with a health service that reports a busy database.
    [Fact]
    public async Task FR17_AHealthFailureAfterAPlainCheck_IsAnEscapedNote_AndTheExitStaysZero()
    {
        Write("src/routes/a.ts", "ok();\n");
        var git = new GitClient(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(30)), CompositionRoot.Executables(), repository.Root);
        var index = new GitIndex(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(30)), CompositionRoot.Executables(), repository.Root);
        var service = new CheckService(
            new YamlRuleFileStore(repository.Root, new GuardedFiles()),
            new CheckTargetSelector(git, git, index, index, repository.Root),
            new NothingFoundRunner(),
            CompositionRoot.CreateRuleTestSuite(repository.Root, DoctorRun.PinnedAstGrep),
            new FailingHealth(),
            repository.Root,
            changedLinesOnly: true);
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var handler = new CheckHandler(
            stdout,
            stderr,
            () => repository.Root,
            _ => Result.Success(),
            (_, _, _) => Task.FromResult(Result<CheckGraph>.Success(new CheckGraph(service, NullLoggerFactory.Instance))),
            new Dictionary<CheckFormat, ICheckReportWriter> { [CheckFormat.Text] = new CheckTextWriter(new FailureMessageRenderer()) },
            DoctorRun.PinnedAstGrep);

        var exitCode = await handler.RunAsync(new CheckOptions(false, false, false, null, CheckFormat.Text, false), CaptureRepository.Token);

        Assert.Equal(
            (0, "", "tenet check: note: rule health was not evaluated: locked \\x1B[2J\n"),
            (exitCode, stdout.ToString(), stderr.ToString()));
    }

    // DECISIONS T4.5-a10 (review R1): --ci checks the last commit, so --staged with it is a usage error and nothing is checked.
    [Fact]
    public void FR10_CiWithStaged_IsAUsageError_ExitTwo()
    {
        Commit("src/routes/a.ts", "ok();\n");
        Write("src/routes/a.ts", "db.query(1);\n");
        repository.Git("add", "--", "src/routes/a.ts");

        Assert.Equal((2, "", "tenet: --ci checks the last commit; it cannot be used with --staged.\n"), Check("--ci", "--staged"));
    }

    // DECISIONS T4.5-a9: a partly staged file over the 1 MiB snippet limit is skipped with a notice and the run goes on;
    // a fully staged file of the same size is still checked as a file.
    [Fact]
    public void FR10_Staged_APartlyStagedFileOver1MiB_IsSkippedWithANotice_AndAFullyStagedOneIsChecked()
    {
        var big = "db.query(1);\n" + string.Concat(Enumerable.Repeat("// " + new string('x', 1021) + "\n", 1100));
        Commit("src/routes/partly.ts", "ok();\n");
        Write("src/routes/partly.ts", big);
        Write("src/routes/whole.ts", big);
        repository.Git("add", "--", "src/routes/partly.ts", "src/routes/whole.ts");
        Write("src/routes/partly.ts", big + "more();\n");

        var (exitCode, stdout, stderr) = Check("--staged", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"message\": \"could not check src/routes/partly.ts: its staged content is over 1 MiB\"", stdout, StringComparison.Ordinal);
        Assert.Contains("\"file\": \"src/routes/whole.ts\",\n      \"line\": 1,", stdout.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("\"file\": \"src/routes/partly.ts\",\n      \"line\": 1,", stdout.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    // --all: every line of every tracked and untracked file, and unused tenet-ignore comments.
    [Fact]
    public void FR10_All_ChecksEveryLine_AndReportsUnusedSuppressions()
    {
        Commit("src/routes/a.ts", "db.old(1);\n// tenet-ignore: no-db not needed here\nok();\n");
        Write("src/routes/b.ts", "db.query(1);\n");

        var (exitCode, stdout, stderr) = Check("--all", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"file\": \"src/routes/a.ts\"", stdout, StringComparison.Ordinal);
        Assert.Contains("\"file\": \"src/routes/b.ts\"", stdout, StringComparison.Ordinal);
        Assert.Contains("\"unused_suppressions\": [\n    {\n      \"file\": \"src/routes/a.ts\",\n      \"line\": 2,", stdout.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    // --files narrows the mode's files; paths are relative to the working folder (W4-d T4.5 (7)).
    [Fact]
    public void FR10_Files_NarrowsTheCheck_RelativeToTheWorkingFolder()
    {
        Write("src/routes/a.ts", "db.query(1);\n");
        Write("src/routes/b.ts", "db.query(1);\n");

        var (exitCode, stdout, stderr) = CheckIn(Path.Combine(repository.Root, "src"), "--files", "routes/b.ts", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("src/routes/b.ts", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("src/routes/a.ts", stdout, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../x.ts")]
    [InlineData("src/../../x.ts")]
    public void RSec9_AFilesPathWithDotDot_IsAUsageError_ExitTwo(string path)
    {
        var (exitCode, _, stderr) = Check("--files", path);

        Assert.Equal(2, exitCode);
        Assert.Contains("--files", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void RSec9_AFilesPathOutsideTheRepository_IsAUsageError_ExitTwo()
    {
        Assert.Equal(2, Check("--files", configFolder).ExitCode);
    }

    [Fact]
    public void RSec9_AFilesPathThroughALink_IsAUsageError_ExitTwo()
    {
        Directory.CreateDirectory(Path.Combine(configFolder, "elsewhere"));
        File.WriteAllText(Path.Combine(configFolder, "elsewhere", "x.ts"), "db.query(1);\n");
        Link(Path.Combine(repository.Root, "linked"), Path.Combine(configFolder, "elsewhere"));

        var (exitCode, _, stderr) = Check("--files", "linked/x.ts");

        Assert.Equal(2, exitCode);
        Assert.Contains("link", stderr, StringComparison.Ordinal);
    }

    // A file reached through a linked folder is never handed to ast-grep, even when git lists it (R-SEC-9).
    [Fact]
    public void RSec9_AnUntrackedFileBelowALinkedFolder_IsNotChecked()
    {
        Directory.CreateDirectory(Path.Combine(configFolder, "elsewhere"));
        File.WriteAllText(Path.Combine(configFolder, "elsewhere", "x.ts"), "db.query(1);\n");
        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        Link(Path.Combine(repository.Root, "src", "routes"), Path.Combine(configFolder, "elsewhere"));

        var (exitCode, stdout, stderr) = Check("--all", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"violations\": []", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoModes_AreAUsageError_ExitTwo()
    {
        var (exitCode, _, stderr) = Check("--staged", "--all");

        Assert.Equal(2, exitCode);
        Assert.Contains("only one of --changed, --staged and --all", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownFormat_IsAUsageError_ExitTwo() => Assert.Equal(2, Check("--format", "xml").ExitCode);

    [Fact]
    public void NoTenetFolder_IsAConfigError_ExitTwo()
    {
        Directory.Delete(Path.Combine(repository.Root, ".tenet"), recursive: true);

        var (exitCode, _, stderr) = Check();

        Assert.Equal(2, exitCode);
        Assert.Contains("tenet init", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInvalidRepoConfig_IsAConfigError_ExitTwo()
    {
        Write(".tenet/config.yml", "version: 1\nchecks:\n  changed_lines_only: maybe\n");

        Assert.Equal(2, Check().ExitCode);
    }

    // DECISIONS YAML-1: an alias to the root was an internal error, exit 3.
    [Fact]
    public void ARepoConfigWithAnAlias_IsAConfigError_ExitTwo()
    {
        Write(".tenet/config.yml", "&r\nversion: 1\nlearning: *r\n");

        var (exitCode, _, stderr) = Check();

        Assert.Equal(2, exitCode);
        Assert.Contains("line 1, column 1: an anchor is not allowed", stderr, StringComparison.Ordinal);
    }

    // A broken rule file is a config error, and the rules that load are still checked (W4-d T4.5 (6)).
    [Fact]
    public void ABrokenRuleFile_IsAConfigError_ExitTwo_AndTheOtherRulesStillRun()
    {
        WriteRule("no-db", "block");
        Write(".tenet/rules/bad-rule.yml", "id: bad-rule\n");
        Write("src/routes/a.ts", "db.query(1);\n");

        var (exitCode, stdout, stderr) = Check();

        Assert.Equal(2, exitCode);
        Assert.Contains("src/routes/a.ts:1", stdout, StringComparison.Ordinal);
        Assert.Contains("rule file not loaded", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingAstGrep_CannotRun_ExitThree()
    {
        Write("src/routes/a.ts", "db.query(1);\n");
        var nowhere = Path.Combine(configFolder, "nowhere");

        var (exitCode, _, stderr) = Check(
            repository.Root, new Tenet.Checks.AstGrep.AstGrepPaths(Path.Combine(nowhere, "ast-grep"), Path.Combine(nowhere, "sgconfig.yml")), []);

        Assert.Equal(3, exitCode);
        Assert.Contains("reinstall Tenet", stderr, StringComparison.Ordinal);
    }

    // --ci checks the last commit, HEAD^1..HEAD, and runs the rule tests; a working-tree change is not looked at.
    [Fact]
    public void FR10_Ci_ChecksTheLastCommit_AndRunsTheRuleTests()
    {
        WriteRuleTests("no-db");
        Commit("src/routes/a.ts", "db.query(1);\n");
        Write("src/routes/b.ts", "db.query(1);\n");

        var (exitCode, stdout, stderr) = Check("--ci", "--format", "json");

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"file\": \"src/routes/a.ts\"", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("src/routes/b.ts", stdout, StringComparison.Ordinal);
        Assert.Contains("\"rule_tests\": {\n    \"passed\": 1,\n    \"failed\": []", stdout.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void FR18_Ci_AFailingRuleTest_ExitOne()
    {
        Write(".tenet/rules/tests/no-db.test.yml", "id: no-db\nvalid:\n  - \"db.query(1);\"\ninvalid:\n  - \"db.query(1);\"\n");
        Commit("README.md", "# changed\n");

        var (exitCode, _, stderr) = Check("--ci");

        Assert.Equal(1, exitCode);
        Assert.Contains("fail no-db:", stderr, StringComparison.Ordinal);
    }

    // W4-f T4.5-1: a shallow CI checkout cannot tell HEAD^1, so the check cannot run.
    [Fact]
    public void FR10_Ci_AShallowCheckout_ExitThree_WithTheFetchDepthHint()
    {
        Commit("src/routes/a.ts", "db.query(1);\n");
        using var clone = CaptureRepository.Create(config: null, withCommit: false);
        Directory.Delete(Path.Combine(clone.Root, ".git"), recursive: true);
        clone.Git("clone", "--quiet", "--depth=1", "--no-local", "file://" + repository.Root.Replace('\\', '/'), ".");
        Directory.CreateDirectory(Path.Combine(clone.Root, ".tenet"));
        File.WriteAllText(Path.Combine(clone.Root, ".tenet", "config.yml"), "version: 1\n");

        var (exitCode, _, stderr) = Check(clone.Root, DoctorRun.PinnedAstGrep, ["--ci"]);

        Assert.Equal(3, exitCode);
        Assert.Contains("CI checkout is shallow; fetch at least 2 commits (fetch-depth: 2)", stderr, StringComparison.Ordinal);
    }

    // A real root commit has no parent: all of it is checked against the empty tree.
    [Fact]
    public void FR10_Ci_ARootCommit_IsWhollyChecked()
    {
        using var root = CaptureRepository.Create(withCommit: false);
        Directory.CreateDirectory(Path.Combine(root.Root, ".tenet", "rules"));
        File.WriteAllText(Path.Combine(root.Root, ".tenet", "rules", "no-db.yml"), RuleText("no-db", "warn"));
        Directory.CreateDirectory(Path.Combine(root.Root, ".tenet", "rules", "tests"));
        File.WriteAllText(Path.Combine(root.Root, ".tenet", "rules", "tests", "no-db.test.yml"), RuleTestFileStoreTests.TestText("no-db"));
        Directory.CreateDirectory(Path.Combine(root.Root, "src", "routes"));
        root.Commit("src/routes/a.ts", "db.query(1);\n", "first commit");

        var (exitCode, stdout, stderr) = Check(root.Root, DoctorRun.PinnedAstGrep, ["--ci", "--format", "json"]);

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Contains("\"file\": \"src/routes/a.ts\"", stdout, StringComparison.Ordinal);
    }

    // W4-f T4.5-2 (security): under --ci a database git tracks is refused, never opened (SPEC.md §5.7).
    [Fact]
    public void RSec6_Ci_ACommittedDatabase_IsRefused_ExitThree()
    {
        Write(".tenet/tenet.db", "planted");
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "commit the database");

        var (exitCode, _, stderr) = Check("--ci");

        Assert.Equal(3, exitCode);
        Assert.Contains("tenet.db", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void FR10_Github_WritesAnnotations()
    {
        WriteRule("no-db", "block");
        Write("src/routes/a.ts", "db.query(1);\n");

        var (exitCode, stdout, _) = Check("--format", "github");

        Assert.Equal(1, exitCode);
        Assert.Equal($"::error file=src/routes/a.ts,line=1,title=tenet::[no-db] {Message}\n", stdout.ReplaceLineEndings("\n"));
    }

    private static string RuleText(string id, string mode) =>
        YamlRuleFileStoreTests.RuleText(id).Replace("mode: warn", "mode: " + mode, StringComparison.Ordinal);

    private void WriteRule(string id, string mode) => Write($".tenet/rules/{id}.yml", RuleText(id, mode));

    private void Link(string link, string target)
    {
        TestLinks.Directory(link, target);
        links.Add(link);
    }

    private void WriteRuleTests(string id) => Write($".tenet/rules/tests/{id}.test.yml", RuleTestFileStoreTests.TestText(id));

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(repository.Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void Commit(string relativePath, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repository.Root, relativePath))!);
        repository.Commit(relativePath, content, "change " + relativePath);
    }

    private (int ExitCode, string Stdout, string Stderr) Check(params string[] options) => Check(repository.Root, DoctorRun.PinnedAstGrep, options);

    private (int ExitCode, string Stdout, string Stderr) CheckIn(string workingDirectory, params string[] options) =>
        Check(workingDirectory, DoctorRun.PinnedAstGrep, options);

    private (int ExitCode, string Stdout, string Stderr) Check(string workingDirectory, Tenet.Checks.AstGrep.AstGrepPaths astGrep, string[] options)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory, folders, new ClaudeHome(repository.ClaudeFolder, null)) { AstGrep = astGrep };
        var exitCode = CompositionRoot.Run(["check", .. options], environment);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed class NothingFoundRunner : ICheckRunner
    {
        public Task<Result<CheckRunResult>> RunAsync(CheckRunRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(Result<CheckRunResult>.Success(new CheckRunResult([], [], [], [])));
    }

    private sealed class FailingHealth : IRuleHealthService
    {
        public Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateAsync(
            IReadOnlyDictionary<string, RuleMode> fileModes, CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<RuleDemotionNotice>>.Failure(new Error(ErrorCode.DatabaseBusy, "locked \u001b[2J")));

        public Task<Result<IReadOnlyList<RuleHealthReport>>> ListAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
