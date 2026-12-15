using System.Text;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Cli.Tests.RulePacks;

/// <summary>
/// <c>tenet rule export</c> and <c>tenet rule import</c> through the CLI's composition root (SPEC.md §2, §7.20; FR-25;
/// DECISIONS P3-13), on real repositories with the pinned ast-grep: export then import round-trips a rule into a proposed
/// candidate, never a rule file; hostile packs are refused without echoing values; import makes no LLM call; one test per
/// exit code.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RulePackVerbTests : IDisposable
{
    private const string NoConsole = """
        id: no-console
        summary: No console.log in src.
        rationale: Logs go through the logger.
        mode: block
        learned_from:
          - kind: words
            by: you
        backtest:
          past_catches: 4
          current_hits: 0
        approved_by: you
        approved_at: 2026-12-11
        check:
          engine: ast-grep
          language: typescript
          files: ["src/**"]
          rule:
            pattern: console.log($$$ARGS)
          fix: logger.info($$$ARGS)
        message: Use the logger.

        """;

    private const string NoConsoleTests = """
        id: no-console
        valid:
          - logger.info(1);
        invalid:
          - console.log(1);

        """;

    private readonly CaptureRepository source = CaptureRepository.Create();
    private readonly CaptureRepository target = CaptureRepository.Create();
    private readonly string packs = Directory.CreateTempSubdirectory("tenet-tests-packs-").FullName;
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly ScriptedLearnLlm llm = new();

    public void Dispose()
    {
        source.Dispose();
        target.Dispose();
        Directory.Delete(packs, recursive: true);
        Directory.Delete(configFolder, recursive: true);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string PackPath => Path.Combine(packs, "acme-rules.yml");

    // FR-25 acceptance: export then import round-trips a rule into a candidate (never a rule file); import makes no LLM call.
    [Fact]
    public async Task FR25_ExportThenImport_RoundTripsARuleIntoAProposedCandidate_NeverARuleFile_WithNoLlmCall()
    {
        WriteRule(source, "no-console", NoConsole, NoConsoleTests);

        var exported = Run(source.Root, "rule", "export", "no-console", "--out", PackPath);

        Assert.Equal((0, ""), (exported.ExitCode, exported.Stderr));
        Assert.Equal($"tenet rule export: 1 rule(s) written to pack acme-rules ({PackPath}).\n", exported.Stdout);
        var pack = File.ReadAllText(PackPath);
        Assert.StartsWith("version: 1\nname: acme-rules\nexported_at: ", pack, StringComparison.Ordinal);
        foreach (var local in new[] { "mode", "approved_by", "approved_at", "backtest", "learned_from" })
        {
            Assert.DoesNotContain(local + ":", pack, StringComparison.Ordinal);
        }

        var imported = Run(target.Root, "rule", "import", PackPath);

        Assert.Equal((0, ""), (imported.ExitCode, imported.Stderr));
        Assert.Equal(
            "tenet rule import: rule 1 (no-console): stored as candidate 1 (no-console).\n"
            + "tenet rule import: 1 candidate(s) stored from pack acme-rules, 0 rule(s) refused.\n",
            imported.Stdout);
        var candidate = (await Candidates(target).GetAsync(1, Token)).Value!;
        Assert.Equal(
            (RuleCandidateOrigin.Imported, RuleCandidateStatus.Proposed, "acme-rules", "no-console", "logger.info($$$ARGS)"),
            (candidate.Origin, candidate.Status, candidate.SourcePack, candidate.SourceRule, candidate.Fix));
        Assert.False(Directory.Exists(Path.Combine(target.Root, ".tenet", "rules")));
        Assert.False(llm.Created);
        Assert.Equal(0, llm.Requests);
    }

    // SPEC.md §7.20 step 4: an id that already exists here gets a numbered suffix.
    [Fact]
    public async Task FR25_ImportingTwice_GivesTheSecondCandidateANumberedSuffix()
    {
        WriteRule(source, "no-console", NoConsole, NoConsoleTests);
        Assert.Equal(0, Run(source.Root, "rule", "export", "no-console", "--out", PackPath).ExitCode);
        WriteRule(target, "no-console", NoConsole, NoConsoleTests);

        var imported = Run(target.Root, "rule", "import", PackPath);

        Assert.Equal(0, imported.ExitCode);
        Assert.Contains("stored as candidate 1 (no-console-2).", imported.Stdout, StringComparison.Ordinal);
        Assert.Equal(("no-console-2", "no-console"), ((await Candidates(target).GetAsync(1, Token)).Value!.RuleId, (await Candidates(target).GetAsync(1, Token)).Value!.SourceRule));
    }

    // R-TEST-11: each hostile rule is refused with its reason, by position, and no value from the pack is echoed.
    [Fact]
    public async Task FR25_AHostilePack_RefusesEachHostileRule_WithoutEchoingValues_AndStoresTheValidOne()
    {
        var imported = Run(target.Root, "rule", "import", Fixture("hostile-rules.yml"));

        Assert.Equal((0, ""), (imported.ExitCode, imported.Stderr));
        var lines = imported.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("tenet rule import: rule 1 (no-console): stored as candidate 1 (no-console).", lines[0]);
        Assert.StartsWith("tenet rule import: rule 2: refused: the pack: line ", lines[1], StringComparison.Ordinal);
        Assert.Equal(16, lines.Length);
        Assert.Equal("tenet rule import: 1 candidate(s) stored from pack hostile-rules, 14 rule(s) refused.", lines[^1]);
        foreach (var value in new[] { "../x", "rules/evil", "evil.so", "attacker", "curl", "https:", "other-rule", "forged", "semgrep", "\u202E", "\u2028" })
        {
            Assert.DoesNotContain(value, imported.Stdout, StringComparison.Ordinal);
        }

        Assert.Equal(["no-console"], (await Candidates(target).ListProposedAsync(Token)).Value.Select(candidate => candidate.RuleId));
        Assert.False(llm.Created);
    }

    [Theory]
    [InlineData("hostile-top-key.yml")]
    [InlineData("hostile-alias.yml")]
    public async Task FR25_AnUnreadablePack_ExitsTwo_AndStoresNothing(string fixture)
    {
        var imported = Run(target.Root, "rule", "import", Fixture(fixture));

        Assert.Equal((2, ""), (imported.ExitCode, imported.Stdout));
        Assert.StartsWith("tenet rule import: the pack cannot be read: the pack: line ", imported.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("attacker", imported.Stderr, StringComparison.Ordinal);
        Assert.Empty((await Candidates(target).ListProposedAsync(Token)).Value);
    }

    [Fact]
    public void FR25_AnOversizedPack_ExitsTwo()
    {
        File.WriteAllText(PackPath, File.ReadAllText(Fixture("valid.yml")) + "#" + new string('x', 1024 * 1024) + "\n");

        var imported = Run(target.Root, "rule", "import", PackPath);

        Assert.Equal(2, imported.ExitCode);
        Assert.Contains("larger than 1048576 bytes or is not UTF-8 text", imported.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void FR25_APackThatIsNotUtf8_ExitsTwo()
    {
        File.WriteAllBytes(PackPath, [.. Encoding.UTF8.GetBytes("version: 1\nname: "), 0xFF, 0xFE, (byte)'\n']);

        var imported = Run(target.Root, "rule", "import", PackPath);

        Assert.Equal(2, imported.ExitCode);
    }

    [Fact]
    public void FR25_AMissingPack_ExitsTwo()
    {
        var imported = Run(target.Root, "rule", "import", PackPath);

        Assert.Equal((2, "tenet rule import: the pack cannot be read: the pack file does not exist.\n"), (imported.ExitCode, imported.Stderr));
    }

    // A pack path is relative to the working folder.
    [Fact]
    public async Task FR25_ARelativePackPath_IsReadFromTheWorkingFolder()
    {
        File.Copy(Fixture("hostile-rules.yml"), Path.Combine(target.Root, "pack.yml"));

        var imported = Run(target.Root, "rule", "import", "pack.yml");

        Assert.Equal(0, imported.ExitCode);
        Assert.Single((await Candidates(target).ListProposedAsync(Token)).Value);
    }

    [Fact]
    public void FR25_APackWhoseEveryRuleIsRefused_ExitsOne()
    {
        File.WriteAllText(PackPath, File.ReadAllText(Fixture("valid.yml")).Replace("""valid: ["orderRepository.list();"]""", "valid: []", StringComparison.Ordinal));

        var imported = Run(target.Root, "rule", "import", PackPath);

        Assert.Equal(1, imported.ExitCode);
        Assert.Equal(
            "tenet rule import: rule 1 (db-via-repository): refused: a rule needs at least one valid test case to be imported (DECISIONS P3-4 e).\n"
            + "tenet rule import: 0 candidate(s) stored from pack acme-backend-rules, 1 rule(s) refused.\n",
            imported.Stdout);
    }

    [Fact]
    public void FR25_ImportOutsideATenetRepository_ExitsTwo()
    {
        using var bare = CaptureRepository.Create(config: null);

        var imported = Run(bare.Root, "rule", "import", Fixture("valid.yml"));

        Assert.Equal(2, imported.ExitCode);
        Assert.StartsWith("tenet: no Tenet repository here", imported.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR25_ImportWithADatabaseNewerThanTenet_ExitsTwo()
    {
        Assert.Equal(0, Run(target.Root, "rule", "import", Fixture("hostile-rules.yml")).ExitCode);
        await using (var connection = await target.Connections.OpenAsync(Token))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO schema_version (version, applied_at) VALUES (999, '2026-12-14T00:00:00.0000000+00:00');";
            await command.ExecuteNonQueryAsync(Token);
        }

        var imported = Run(target.Root, "rule", "import", Fixture("hostile-rules.yml"));

        Assert.Equal((2, ""), (imported.ExitCode, imported.Stdout));
        Assert.StartsWith("tenet rule import: The database is at schema version 999,", imported.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void FR25_ImportWithNoArgument_ExitsTwo()
    {
        Assert.Equal(2, Run(target.Root, "rule", "import").ExitCode);
    }

    // DECISIONS P3-13 (10): a check engine that cannot run stops the import with exit 3.
    [Fact]
    public void FR25_ACheckEngineThatCannotRun_ExitsThree()
    {
        var imported = Run(target.Root, astGrep: new Tenet.Checks.AstGrep.AstGrepPaths(Path.Combine(packs, "no-ast-grep"), Path.Combine(packs, "no-sgconfig.yml")), "rule", "import", Fixture("valid.yml"));

        Assert.Equal(3, imported.ExitCode);
        Assert.Contains("tenet rule import: stopped: ", imported.Stderr, StringComparison.Ordinal);
    }

    // DECISIONS P3-13 (1): a rule with no valid case is written, with a warning on stderr.
    [Fact]
    public void FR25_ExportOfARuleWithNoValidCase_WarnsAndExitsZero()
    {
        WriteRule(source, "no-console", NoConsole, NoConsoleTests.ReplaceLineEndings("\n").Replace("valid:\n  - logger.info(1);\n", "valid: []\n", StringComparison.Ordinal));

        var exported = Run(source.Root, "rule", "export", "no-console", "--out", PackPath);

        Assert.Equal(0, exported.ExitCode);
        Assert.Equal("tenet rule export: warning: rule no-console has no valid test case; tenet rule import refuses such a rule until one is added.\n", exported.Stderr);
        Assert.True(File.Exists(PackPath));
    }

    [Fact]
    public void FR25_ExportWithARelativeOut_WritesInTheWorkingFolder()
    {
        WriteRule(source, "no-console", NoConsole, NoConsoleTests);

        Assert.Equal(0, Run(source.Root, "rule", "export", "no-console", "--out", "team-rules.yaml").ExitCode);

        Assert.StartsWith("version: 1\nname: team-rules\n", File.ReadAllText(Path.Combine(source.Root, "team-rules.yaml")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../x", "acme-rules.yml")]
    [InlineData("no-console", "Acme Rules.yml")]
    public void FR25_ExportUsageErrors_ExitTwo_AndWriteNothing(string id, string fileName)
    {
        WriteRule(source, "no-console", NoConsole, NoConsoleTests);

        var exported = Run(source.Root, "rule", "export", id, "--out", Path.Combine(packs, fileName));

        Assert.Equal((2, ""), (exported.ExitCode, exported.Stdout));
        Assert.Empty(Directory.EnumerateFileSystemEntries(packs));
    }

    [Fact]
    public void FR25_ExportWithNoIdOrNoOut_ExitsTwo()
    {
        Assert.Equal(2, Run(source.Root, "rule", "export", "--out", PackPath).ExitCode);
        Assert.Equal(2, Run(source.Root, "rule", "export", "no-console").ExitCode);
    }

    [Fact]
    public void FR25_ExportOfAnUnknownRule_ExitsOne_AndWritesNothing()
    {
        WriteRule(source, "no-console", NoConsole, NoConsoleTests);

        var exported = Run(source.Root, "rule", "export", "no-console", "no-such-rule", "--out", PackPath);

        Assert.Equal((1, "tenet rule export: nothing written: no approved rule has the id no-such-rule.\n"), (exported.ExitCode, exported.Stderr));
        Assert.False(File.Exists(PackPath));
    }

    [Fact]
    public void FR25_ExportIntoAMissingFolder_ExitsOne()
    {
        WriteRule(source, "no-console", NoConsole, NoConsoleTests);

        var exported = Run(source.Root, "rule", "export", "no-console", "--out", Path.Combine(packs, "missing", "acme-rules.yml"));

        Assert.Equal(1, exported.ExitCode);
        Assert.False(Directory.Exists(Path.Combine(packs, "missing")));
    }

    [Fact]
    public void FR25_ExportOutsideAGitRepository_ExitsOne()
    {
        var exported = Run(packs, "rule", "export", "no-console", "--out", PackPath);

        Assert.Equal(1, exported.ExitCode);
    }

    [Fact]
    public void FR25_ExportWithAnInvalidRepoConfig_ExitsTwo()
    {
        using var broken = CaptureRepository.Create(config: "version: 1\nnot_a_key: 1\n");

        var exported = Run(broken.Root, "rule", "export", "no-console", "--out", PackPath);

        Assert.Equal(2, exported.ExitCode);
    }

    private static string Fixture(string name) => Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "rule-packs", name);

    private static SqliteRuleCandidateStore Candidates(CaptureRepository repository) => new(repository.Connections);

    private static void WriteRule(CaptureRepository repository, string id, string rule, string tests)
    {
        var rules = Path.Combine(repository.Root, ".tenet", "rules");
        Directory.CreateDirectory(Path.Combine(rules, "tests"));
        File.WriteAllText(Path.Combine(rules, id + ".yml"), rule.ReplaceLineEndings("\n"));
        File.WriteAllText(Path.Combine(rules, "tests", id + ".test.yml"), tests.ReplaceLineEndings("\n"));
    }

    private (int ExitCode, string Stdout, string Stderr) Run(string workingDirectory, params string[] args) =>
        Run(workingDirectory, DoctorRun.PinnedAstGrep, args);

    private (int ExitCode, string Stdout, string Stderr) Run(string workingDirectory, Tenet.Checks.AstGrep.AstGrepPaths astGrep, params string[] args)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory, folders, new ClaudeHome(source.ClaudeFolder, null)) { AstGrep = astGrep };
        var exitCode = CompositionRoot.Run(args, environment, llm, new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
