using System.Globalization;
using System.Text.Json;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Backtest;

/// <summary>
/// <c>tenet backtest &lt;rule-id&gt;</c> through the CLI's composition root (SPEC.md §2, §7.6; DECISIONS P3-6 (k), (l)),
/// on a real repository with the pinned ast-grep the build fetched and checked: one test per exit code.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BacktestVerbTests : IDisposable
{
    private const string NoConsole = """
        id: no-console
        summary: No console.log in src.
        rationale: Logs go through the logger.
        mode: warn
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
        message: Use the logger.

        """;

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    [Fact]
    public void FR08_Backtest_PrintsTheCountsCatchesAndHits_WritesNothing_AndExitsZero()
    {
        WriteRule("no-console", NoConsole);
        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        var added = repository.Commit("src/a.ts", "console.log(1);\n", "add a log");
        var fixedBy = repository.Commit("src/a.ts", "logger.info(1);\n", "use the logger");
        repository.Commit("src/b.ts", "x();\nconsole.log(2);\n", "another log");
        var rule = File.ReadAllText(RulePath("no-console"));

        var (exitCode, stdout, stderr) = Backtest("no-console");

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Equal(
            "tenet: backtest no-console: 1 past catch(es) in the last 3 commit(s) touching its files; 1 current hit(s).\n"
            + $"past catch   {added[..12]}  src/a.ts:1  (fixed in {fixedBy[..12]})\n"
            + "current hit  src/b.ts:2\n",
            stdout);
        Assert.Equal(rule, File.ReadAllText(RulePath("no-console")));
        Assert.False(File.Exists(repository.DatabasePath));
    }

    [Fact]
    public void FR08_Backtest_InARepositoryWithNoCommit_ExitsZero()
    {
        using var empty = CaptureRepository.Create(withCommit: false);
        Directory.CreateDirectory(Path.Combine(empty.Root, ".tenet", "rules"));
        File.WriteAllText(Path.Combine(empty.Root, ".tenet", "rules", "no-console.yml"), NoConsole.ReplaceLineEndings("\n"));

        var (exitCode, stdout, _) = Backtest("no-console", empty.Root);

        Assert.Equal(0, exitCode);
        Assert.StartsWith("tenet: backtest no-console: 0 past catch(es) in the last 0 commit(s)", stdout, StringComparison.Ordinal);
    }

    // R-SEC-9: a file name with an escape sequence is printed escaped. Windows refuses control characters in names.
    [Fact]
    public void FR08_AFileNameWithAnEscapeSequence_IsPrintedEscaped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows refuses a control character in a file name.");
        WriteRule("no-console", NoConsole);
        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        repository.Commit("src/\u001b[31m.ts", "console.log(1);\n", "a log in an odd name");

        var (exitCode, stdout, _) = Backtest("no-console");

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain('\u001b', stdout);
        Assert.Contains("current hit  src/\\x1B[31m.ts:1", stdout, StringComparison.Ordinal);
    }

    // DECISIONS P3-6b: a proposed candidate is backtested from its stored fields and the new evidence is stored, unlabelled.
    [Fact]
    public async Task FR08_ACandidateId_BacktestsTheProposedCandidate_StoresItsEvidence_AndExitsZero()
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        var added = repository.Commit("src/a.ts", "console.log(1);\n", "add a log");
        var fixedBy = repository.Commit("src/a.ts", "logger.info(1);\n", "use the logger");
        repository.Commit("src/b.ts", "x();\nconsole.log(2);\n", "another log");
        var id = await AddCandidateAsync();

        var (exitCode, stdout, stderr) = Backtest(id.ToString(CultureInfo.InvariantCulture));

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Equal(
            $"tenet: backtest {id}: 1 past catch(es) in the last 3 commit(s) touching its files; 1 current hit(s).\n"
            + $"past catch   {added[..12]}  src/a.ts:1  (fixed in {fixedBy[..12]})\n"
            + "current hit  src/b.ts:2\n"
            + $"tenet: backtest {id}: evidence stored.\n",
            stdout);
        var stored = (await Candidates.GetAsync(id, CaptureRepository.Token)).Value!;
        using var evidence = JsonDocument.Parse(stored.BacktestJson);
        Assert.Equal((1, 1, RuleCandidateStatus.Proposed), (
            evidence.RootElement.GetProperty("past_catch_count").GetInt32(),
            evidence.RootElement.GetProperty("current_hit_count").GetInt32(),
            stored.Status));
        Assert.Equal(JsonValueKind.Null, evidence.RootElement.GetProperty("current_hits")[0].GetProperty("label").ValueKind);
    }

    [Theory]
    [InlineData(RuleCandidateStatus.Approved, "candidate {0} is approved: use its rule id (tenet backtest no-console).")]
    [InlineData(RuleCandidateStatus.Rejected, "candidate {0} is rejected: only a proposed candidate is backtested.")]
    public async Task FR08_ADecidedCandidate_ExitsTwo_AndItsEvidenceIsKept(RuleCandidateStatus decided, string message)
    {
        var id = await AddCandidateAsync();
        Assert.True((await Candidates.TransitionAsync(id, decided, CaptureRepository.Token)).Value);

        var (exitCode, stdout, stderr) = Backtest(id.ToString(CultureInfo.InvariantCulture));

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.Equal($"tenet: backtest failed: {string.Format(CultureInfo.InvariantCulture, message, id)}\n", stderr);
        Assert.Equal(StoredBacktest, (await Candidates.GetAsync(id, CaptureRepository.Token)).Value!.BacktestJson);
    }

    // DECISIONS P3-6b (f): a database written by a newer Tenet exits 2, as for tenet sync and tenet learn; it is not changed.
    [Fact]
    public async Task FR08_ACandidateIdInADatabaseNewerThanTenet_ExitsTwo()
    {
        var id = await AddCandidateAsync();
        await using (var connection = await repository.Connections.OpenAsync(CaptureRepository.Token))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO schema_version (version, applied_at) VALUES (999, '2026-12-13T00:00:00.0000000+00:00');";
            await command.ExecuteNonQueryAsync(CaptureRepository.Token);
        }

        var (exitCode, stdout, stderr) = Backtest(id.ToString(CultureInfo.InvariantCulture));

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet: backtest failed: The database is at schema version 999,", stderr, StringComparison.Ordinal);
        Assert.Equal(StoredBacktest, (await Candidates.GetAsync(id, CaptureRepository.Token)).Value!.BacktestJson);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("99999999999999999999999")]
    public void FR08_AnUnknownCandidateId_ExitsTwo(string id)
    {
        var (exitCode, stdout, stderr) = Backtest(id);

        Assert.Equal((2, "", "tenet: backtest failed: no candidate has this id.\n"), (exitCode, stdout, stderr));
    }

    [Fact]
    public void FR08_AnUnknownRuleId_ExitsTwo()
    {
        WriteRule("no-console", NoConsole);

        var (exitCode, _, stderr) = Backtest("no-such-rule");

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: backtest failed: no approved rule has this id", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void FR08_ARuleFileThatDoesNotLoad_ExitsTwo_WithItsReason()
    {
        WriteRule("no-console", NoConsole.Replace("mode: warn", "mode: loud", StringComparison.Ordinal));

        var (exitCode, _, stderr) = Backtest("no-console");

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: backtest failed: .tenet/rules/no-console.yml:", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void FR08_NoArgument_ExitsTwo()
    {
        var (exitCode, _, _) = Run(repository.Root, "backtest");

        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void FR08_OutsideATenetRepository_ExitsTwo()
    {
        using var bare = CaptureRepository.Create(config: null);

        var (exitCode, _, stderr) = Backtest("no-console", bare.Root);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: no Tenet repository here", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void FR08_AnInvalidRepoConfig_ExitsTwo()
    {
        using var broken = CaptureRepository.Create(config: "version: 1\nnot_a_key: 1\n");

        var (exitCode, _, stderr) = Backtest("no-console", broken.Root);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: backtest failed: ", stderr, StringComparison.Ordinal);
    }

    // A rule ast-grep rejects is a check engine failure: exit 1.
    [Fact]
    public void FR08_ACheckEngineFailure_ExitsOne()
    {
        WriteRule("no-console", NoConsole.Replace("pattern: console.log($$$)", "kind: no_such_kind", StringComparison.Ordinal));
        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        repository.Commit("src/a.ts", "console.log(1);\n", "add a log");

        var (exitCode, stdout, stderr) = Backtest("no-console");

        Assert.Equal((1, ""), (exitCode, stdout));
        Assert.StartsWith("tenet: backtest failed: ", stderr, StringComparison.Ordinal);
    }

    private const string StoredBacktest = """{"version":1}""";

    private SqliteRuleCandidateStore Candidates => new(repository.Connections);

    // A rule from words with the no-console check, stored as tenet learn --rule would (DECISIONS P3-4).
    private async Task<long> AddCandidateAsync()
    {
        Assert.True((await new MigrationRunner(repository.Connections, new SystemClock(), TenetMigrations.CreateReader().Read())
            .MigrateAsync(CaptureRepository.Token)).IsSuccess);
        var redactor = Redactor.Create([]).Value;
        var rule = new NewCandidateRule(
            "no-console",
            redactor.Redact("No console.log in src."),
            redactor.Redact("Logs go through the logger."),
            "typescript",
            [redactor.Redact("src/**")],
            redactor.Redact("""{"pattern":"console.log($$$)"}"""),
            null,
            null,
            redactor.Redact("Use the logger."));
        NewCandidateExample[] examples =
        [
            new(CandidateExampleKind.Invalid, redactor.Redact("console.log(1);"), CandidateExampleSource.Developer),
            new(CandidateExampleKind.Valid, redactor.Redact("logger.info(1);"), CandidateExampleSource.Developer),
        ];
        return (await Candidates.AddAsync(NewRuleCandidate.Words(rule, examples, redactor.Redact(StoredBacktest)), CaptureRepository.Token))
            .Value!.Value;
    }

    private string RulePath(string id) => Path.Combine(repository.Root, ".tenet", "rules", id + ".yml");

    private void WriteRule(string id, string text)
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "rules"));
        File.WriteAllText(RulePath(id), text.ReplaceLineEndings("\n"));
    }

    private (int ExitCode, string Stdout, string Stderr) Backtest(string id, string? workingDirectory = null) =>
        Run(workingDirectory ?? repository.Root, "backtest", id);

    private (int ExitCode, string Stdout, string Stderr) Run(string workingDirectory, params string[] args)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            AstGrep = DoctorRun.PinnedAstGrep,
        };
        var exitCode = CompositionRoot.Run(args, environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
