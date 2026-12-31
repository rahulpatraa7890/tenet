using System.Globalization;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Wrong;

/// <summary>
/// The health evaluation at the end of <c>tenet wrong</c> (SPEC.md §7.12; DECISIONS W4-f T4.9-1, T4.10-5; T4.9-a4,
/// T4.10-r3), through the CLI's composition root with the default rules settings (sample 10, limit 0.10): marking the
/// false alarm that takes the rule's rate above the limit demotes it one step locally and prints the notice.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WrongHealthTests : IDisposable
{
    private const string Notice = "tenet: rule no-console demoted locally to warn (false alarms 2/10); see tenet review\n";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    [Fact]
    public async Task FR17_AMarkThatMakesTheRulePoor_DemotesItLocally_AndPrintsTheNotice()
    {
        WriteRule("block");
        var ids = await RecordBreaksAsync(10);
        Assert.True((await Store().TransitionAsync([ids[0]], ViolationStatus.Wrong, null, Token)).Value);

        var (exitCode, stdout, stderr) = Wrong($"{ids[1]}", "--reason", "not-wanted");

        Assert.Equal((0, $"tenet: violation {ids[1]} marked not-wanted.\n" + Notice, ""), (exitCode, stdout, stderr));
        Assert.Equal("warn", await repository.ScalarAsync("SELECT demoted_to FROM rule_local_demotions WHERE rule_id = 'no-console';"));
    }

    [Fact]
    public async Task FR17_AMarkThatLeavesTheRuleHealthy_PrintsNoNotice()
    {
        WriteRule("block");
        var ids = await RecordBreaksAsync(10);

        var (exitCode, stdout, _) = Wrong($"{ids[0]}", "--reason", "mismatch");

        Assert.Equal((0, $"tenet: violation {ids[0]} marked mismatch.\n"), (exitCode, stdout));
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
    }

    // Only the marked violation's rule is evaluated (W4-f T4.10-1): another poor rule is left for its own next run.
    [Fact]
    public async Task FR17_OnlyTheMarkedViolationsRule_IsEvaluated()
    {
        WriteRule("block");
        var ids = await RecordBreaksAsync(10);
        var others = await RecordBreaksAsync(10, "other-rule");
        Assert.True((await Store().TransitionAsync([.. others.Take(5)], ViolationStatus.Wrong, null, Token)).Value);

        var (_, stdout, _) = Wrong($"{ids[0]}", "--reason", "mismatch");

        Assert.Equal($"tenet: violation {ids[0]} marked mismatch.\n", stdout);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_local_demotions;"));
    }

    private void WriteRule(string mode)
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "rules"));
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "rules", "no-console.yml"), $"""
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

            """);
    }

    private (int ExitCode, string Stdout, string Stderr) Wrong(params string[] arguments)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null));
        var exitCode = CompositionRoot.Run(["wrong", .. arguments], environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private SqliteViolationStore Store() => new(repository.Connections);

    // Distinct breaks of the rule an hour ago, in block mode.
    private async Task<IReadOnlyList<long>> RecordBreaksAsync(int count, string ruleId = "no-console")
    {
        Assert.True((await new MigrationRunner(repository.Connections, new SystemClock(), TenetMigrations.CreateReader().Read()).MigrateAsync(Token)).IsSuccess);
        var redactor = Redactor.Create([]).Value;
        var recorded = await Store().RecordAsync(
            [
                .. Enumerable.Range(1, count).Select(line => new NewViolation(
                    ruleId,
                    RuleMode.Block,
                    redactor.Redact(ModelName.Unknown),
                    null,
                    ViolationSource.Check,
                    null,
                    redactor.Redact("src/a.ts"),
                    line,
                    line.ToString("x64", CultureInfo.InvariantCulture),
                    0,
                    DateTimeOffset.UtcNow.AddHours(-1),
                    ViolationStatus.Open,
                    null)),
            ],
            Token);
        return [.. recorded.Value.Select(violation => violation.Id)];
    }
}
