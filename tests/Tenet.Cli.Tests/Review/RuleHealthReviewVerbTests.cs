using System.Globalization;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Review;

/// <summary>
/// The rule-health listing at the top of <c>tenet review</c> through the CLI's composition root (SPEC.md §7.12; FR-17;
/// DECISIONS W4-f T4.10-1, T4.10-4, T4.10-5), on a real repository and database with the default rules settings (window
/// 30 days, sample 10, limit 0.10): health is evaluated at the start, a poor rule is demoted one step locally and listed
/// before the candidates, also when none is waiting; <c>w</c> writes the demoted mode into the rule file, <c>c</c> clears
/// the local demotion. Tenet itself never raises a mode (hard rule 12).
/// </summary>
[Trait("Category", "Integration")]
public sealed class RuleHealthReviewVerbTests : IDisposable
{
    private const string RuleId = "no-console";
    private const string NoCandidate = "tenet review: no rule candidate is waiting for review.\n";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    public RuleHealthReviewVerbTests()
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "rules"));
        File.WriteAllText(RulePath, Rule("block"));
    }

    private static CancellationToken Token => CaptureRepository.Token;

    private string RulePath => Path.Combine(repository.Root, ".tenet", "rules", RuleId + ".yml");

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // 2 of 10 breaks marked wrong is a rate of 0.20, above 0.10: block becomes warn on this machine, the file is unchanged.
    [Fact]
    public async Task FR17_APoorRule_IsDemotedLocally_AndListedFirst_AlsoWithNoCandidate()
    {
        await AddBreaksAsync(reported: 10, wrong: 2);

        var (exitCode, stdout, _) = Review("s\n");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            "tenet review: 1 rule(s) with a local demotion or poor health (false-alarm rate above rules.max_false_alarm_rate):\n"
            + "rule no-console: mode block in its rule file\n"
            + $"  demoted locally to warn on {Today} (false-alarm rate 0.20 over 10 reported)\n"
            + "  no warn or block violation since the demotion in the health window\n"
            + "  to change the rule, edit .tenet/rules/no-console.yml by hand, then run tenet rule test no-console\n"
            + "[w]rite the demotion into the rule file, [c]lear the local demotion, [s]kip, [q]uit? "
            + NoCandidate,
            stdout);
        Assert.Equal("warn", await repository.ScalarAsync("SELECT demoted_to FROM rule_local_demotions WHERE rule_id = 'no-console';"));
        Assert.Equal(Rule("block"), File.ReadAllText(RulePath));
    }

    [Fact]
    public async Task FR17_Write_PutsTheDemotedModeIntoTheRuleFile_AndClearsTheDemotion()
    {
        await AddBreaksAsync(reported: 10, wrong: 2);

        var (exitCode, stdout, _) = Review("w\n");

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet review: no-console mode set to warn in .tenet/rules/no-console.yml.\n", stdout, StringComparison.Ordinal);
        Assert.Contains("tenet review: note: the local demotion of no-console was cleared: the mode in its rule file applies again.\n", stdout, StringComparison.Ordinal);
        Assert.Contains("mode: warn\n", File.ReadAllText(RulePath).ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
        Assert.Equal("warn", await repository.ScalarAsync("SELECT mode FROM rules WHERE id = 'no-console';"));
    }

    [Fact]
    public async Task FR17_Clear_DeletesTheLocalDemotion_AndLeavesTheRuleFile()
    {
        await AddBreaksAsync(reported: 10, wrong: 2);

        var (exitCode, stdout, _) = Review("c\n");

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet review: the local demotion of no-console is cleared; it runs in its rule file's mode again.\n", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
        Assert.Equal(Rule("block"), File.ReadAllText(RulePath));
    }

    [Theory]
    [InlineData("q\n")]
    [InlineData("")]
    public async Task FR17_QuitOrTheEndOfInput_EndsTheSessionBeforeTheCandidates(string input)
    {
        await AddBreaksAsync(reported: 10, wrong: 2);

        var (exitCode, stdout, _) = Review(input);

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain(NoCandidate, stdout, StringComparison.Ordinal);
        Assert.Equal("warn", await repository.ScalarAsync("SELECT demoted_to FROM rule_local_demotions WHERE rule_id = 'no-console';"));
    }

    [Fact]
    public async Task FR17_AnUnknownAnswer_AsksAgain()
    {
        await AddBreaksAsync(reported: 10, wrong: 2);

        var (_, stdout, _) = Review("x\nc\n");

        Assert.Equal(2, CountOf(stdout, "[w]rite the demotion"));
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
    }

    // A rate at the limit is not above it; nothing is listed and the review reads as before.
    [Fact]
    public async Task FR17_AHealthyRule_IsNotListed_AndNotDemoted()
    {
        await AddBreaksAsync(reported: 10, wrong: 1);

        var (exitCode, stdout, _) = Review(string.Empty);

        Assert.Equal((0, NoCandidate), (exitCode, stdout));
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
    }

    private static string Today => DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Rule(string mode) => $"""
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
        message: Use the logger.

        """;

    private static int CountOf(string text, string part) =>
        (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;

    // Distinct breaks of the rule a day ago in block mode, the first `wrong` of them marked wrong (a mismatch).
    private async Task AddBreaksAsync(int reported, int wrong)
    {
        var connections = repository.Connections;
        Assert.True((await new MigrationRunner(connections, new SystemClock(), TenetMigrations.CreateReader().Read()).MigrateAsync(Token)).IsSuccess);
        var store = new SqliteViolationStore(connections);
        var at = DateTimeOffset.UtcNow.AddDays(-1);
        var recorded = await store.RecordAsync(
            [
                .. Enumerable.Range(1, reported).Select(line => new NewViolation(
                    RuleId,
                    RuleMode.Block,
                    redactor.Redact("unknown"),
                    null,
                    ViolationSource.Check,
                    null,
                    redactor.Redact("src/a.ts"),
                    line,
                    line.ToString("x64", CultureInfo.InvariantCulture),
                    0,
                    at,
                    ViolationStatus.Open,
                    null)),
            ],
            Token);
        Assert.True(recorded.IsSuccess);
        Assert.True((await store.TransitionAsync([.. recorded.Value.Take(wrong).Select(violation => violation.Id)], ViolationStatus.Wrong, null, Token)).IsSuccess);
    }

    private (int ExitCode, string Stdout, string Stderr) Review(string input)
    {
        using var stdin = new StringReader(input);
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            AstGrep = DoctorRun.PinnedAstGrep,
            Input = stdin,
            Variables = new NoVariables(),
        };
        var exitCode = CompositionRoot.Run(["review"], environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed class NoVariables : IEnvironmentVariables
    {
        public string? Get(string name) => null;
    }
}
