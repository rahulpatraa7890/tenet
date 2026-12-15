using Tenet.Checks.RuleFiles;
using Tenet.Cli.Init;
using Tenet.Cli.ModeChange;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.ModeChange;

/// <summary>
/// <c>tenet rule mode</c> through the CLI's composition root (SPEC.md §2, §4, §5.5, §7.12; FR-17; DECISIONS W4-d T4.9 (2)-(4))
/// on a real repository: the rule file, the AGENTS.md block, the local demotion and the rules index, and one test per exit
/// code. No ast-grep is given: the verb must not need one.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RuleModeVerbTests : IDisposable
{
    private const string Begin = "<!-- tenet:begin (generated; do not edit by hand) -->";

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

    public RuleModeVerbTests()
    {
        Write(".tenet/rules/no-console.yml", NoConsole);
        Write("AGENTS.md", $"# Ours\n\n{Begin}\nold\n<!-- tenet:end -->\n");
    }

    private static CancellationToken Token => CaptureRepository.Token;

    private string RuleText => File.ReadAllText(Path.Combine(repository.Root, ".tenet", "rules", "no-console.yml"));

    private string AgentsText => File.ReadAllText(Path.Combine(repository.Root, "AGENTS.md"));

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // Only the mode changes in the rule file; approved_by and approved_at stay; the block lists the rule in block mode.
    [Fact]
    public async Task FR17_ANewMode_IsWrittenIntoTheRuleFile_AndTheBlockIsUpdated()
    {
        var (exitCode, stdout, stderr) = Mode("no-console", "block");

        Assert.Equal((0, "tenet: no-console mode set to block.\n", ""), (exitCode, stdout, stderr));
        var rule = Assert.Single((await new YamlRuleFileStore(repository.Root, new GuardedFiles()).LoadAllAsync(Token)).Value.Rules);
        Assert.Equal((RuleMode.Block, "you", new DateOnly(2026, 12, 11)), (rule.Mode, rule.ApprovedBy, rule.ApprovedAt));
        Assert.Equal(
            ("No console.log in src.", "Logs go through the logger.", "Use the logger.", """{"pattern":"console.log($$$)"}"""),
            (rule.Summary, rule.Rationale, rule.Message, rule.Check.Rule.GetRawText()));
        Assert.Contains("- [no-console] No console.log in src.", AgentsText, StringComparison.Ordinal);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // SPEC.md §5.5: off and shadow rules are not listed in AGENTS.md.
    [Fact]
    public void FR17_Off_TakesTheRuleOutOfTheBlock()
    {
        Assert.Equal(0, Mode("no-console", "off").ExitCode);

        Assert.Contains("mode: off", RuleText, StringComparison.Ordinal);
        Assert.DoesNotContain("[no-console]", AgentsText, StringComparison.Ordinal);
    }

    // DECISIONS W4-d T4.9 (3): the developer's mode replaces the local demotion, with a note; the index follows the file.
    [Fact]
    public async Task FR17_ALocalDemotion_IsCleared_WithANote_AndTheIndexIsRebuilt()
    {
        await MigrateAsync();
        var health = new SqliteRuleHealthStore(repository.Connections);
        Assert.True((await health.DemoteAsync(new RuleLocalDemotion("no-console", RuleMode.Shadow, 0.5, 20, DateTimeOffset.UnixEpoch), Token)).Value);

        var (exitCode, stdout, _) = Mode("no-console", "block");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            "tenet: no-console mode set to block.\n"
            + "tenet rule mode: note: the local demotion of no-console was cleared: the mode in its rule file applies again.\n",
            stdout);
        Assert.Empty((await health.ListDemotionsAsync(Token)).Value);
        Assert.Equal(RuleMode.Block, Assert.Single((await new SqliteRuleIndex(repository.Connections).ListAsync(Token)).Value).Mode);
    }

    // DECISIONS W4-d T4.9 (4), T4.9-a2 (iii): the current mode writes nothing, not even the demotion, and says that the
    // demotion still applies.
    [Fact]
    public async Task FR17_TheCurrentMode_SaysSo_AndWritesNothing()
    {
        await MigrateAsync();
        var health = new SqliteRuleHealthStore(repository.Connections);
        Assert.True((await health.DemoteAsync(new RuleLocalDemotion("no-console", RuleMode.Shadow, 0.5, 20, DateTimeOffset.UnixEpoch), Token)).Value);
        var agents = AgentsText;

        var (exitCode, stdout, _) = Mode("no-console", "warn");

        Assert.Equal(
            (0, "tenet: no-console is already warn.\ntenet rule mode: note: a local demotion to shadow still applies; clear it in tenet review.\n"),
            (exitCode, stdout));
        Assert.Equal(NoConsole, RuleText);
        Assert.Equal(agents, AgentsText);
        Assert.Single((await health.ListDemotionsAsync(Token)).Value);
    }

    // DECISIONS P3-10 (a): with no block in AGENTS.md, the mode is set and the note says to run tenet init.
    [Fact]
    public void FR17_WithoutAnAgentsBlock_TheModeIsSet_WithTheInitNote()
    {
        File.Delete(Path.Combine(repository.Root, "AGENTS.md"));

        var (exitCode, stdout, _) = Mode("no-console", "block");

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet rule mode: note: AGENTS.md has no Tenet block", stdout, StringComparison.Ordinal);
        Assert.Contains("run tenet init", stdout, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(repository.Root, "AGENTS.md")));
        Assert.Contains("mode: block", RuleText, StringComparison.Ordinal);
    }

    [Fact]
    public void FR17_AnUnknownRuleId_IsExitOne()
    {
        var (exitCode, stdout, stderr) = Mode("no-such-rule", "block");

        Assert.Equal((1, ""), (exitCode, stdout));
        Assert.StartsWith("tenet rule mode: unknown rule id no-such-rule", stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no-console", "Block")]
    [InlineData("no-console", "strict")]
    [InlineData("No-Console", "block")]
    [InlineData("2024", "block")]
    public void FR17_AnInvalidModeWordOrRuleId_IsExitTwo(string ruleId, string mode)
    {
        var (exitCode, _, stderr) = Mode(ruleId, mode);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet rule mode: ", stderr, StringComparison.Ordinal);
        Assert.Equal(NoConsole, RuleText);
    }

    [Fact]
    public void FR17_ARuleFileThatDoesNotLoad_IsExitTwo()
    {
        Write(".tenet/rules/broken.yml", NoConsole.Replace("id: no-console", "id: broken", StringComparison.Ordinal) + "extra: 1\n");

        var (exitCode, _, stderr) = Mode("broken", "off");

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet rule mode: ", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("mode: off", File.ReadAllText(Path.Combine(repository.Root, ".tenet", "rules", "broken.yml")), StringComparison.Ordinal);
    }

    [Fact]
    public void FR17_AnInvalidRepoConfig_IsExitTwo()
    {
        Write(".tenet/config.yml", "version: 1\nllm:\n  provider: openai\n");

        Assert.Equal(2, Mode("no-console", "off").ExitCode);
        Assert.Equal(NoConsole, RuleText);
    }

    // DECISIONS T4.9-a1, a3: a database git tracks is refused; the mode is still set, with a note (off always works).
    [Fact]
    public async Task FR17_ATrackedDatabase_IsANote_AndTheModeIsStillSet()
    {
        await MigrateAsync();
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "plant a database");

        var (exitCode, stdout, stderr) = Mode("no-console", "off");

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.StartsWith(
            "tenet: no-console mode set to off.\ntenet rule mode: note: the local demotion was not cleared and the rules index was not rebuilt: ",
            stdout,
            StringComparison.Ordinal);
        Assert.Contains("tracked by git", stdout, StringComparison.Ordinal);
        Assert.Contains("mode: off", RuleText, StringComparison.Ordinal);
    }

    // SPEC.md §5.7: a database file that is a link is refused; the mode is still set, with a note.
    [Fact]
    public void FR17_ALinkedDatabase_IsANote_AndTheModeIsStillSet()
    {
        var outside = Path.Combine(configFolder, "outside.db");
        File.WriteAllText(outside, "");
        DatabaseLinks.CreateOrSkip(repository.DatabasePath, outside);

        var (exitCode, stdout, _) = Mode("no-console", "off");

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet rule mode: note: the local demotion was not cleared and the rules index was not rebuilt: ", stdout, StringComparison.Ordinal);
        Assert.Contains("link", stdout, StringComparison.Ordinal);
        Assert.Contains("mode: off", RuleText, StringComparison.Ordinal);
        Assert.Equal("", File.ReadAllText(outside));
    }

    // Repository text in a problem or a note is escaped as doctor escapes it (SPEC.md §7.14), so it cannot drive the terminal.
    [Theory]
    [InlineData(RuleModeChangeOutcome.Changed, 0)]
    [InlineData(RuleModeChangeOutcome.AlreadyInMode, 0)]
    [InlineData(RuleModeChangeOutcome.NotLoaded, 2)]
    public async Task FR17_AControlCharacterInANoteOrAProblem_IsEscaped(RuleModeChangeOutcome outcome, int expectedExit)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var report = new RuleModeChangeReport(outcome, ["note \u001b[2J\rhidden"], "problem \u001b[2J\rhidden");
        var handler = new RuleModeHandler(stdout, stderr, () => repository.Root, _ => Result<IRuleModeChange>.Success(new FixedChange(report)));

        var exitCode = await handler.RunAsync("no-console", "block", Token);

        Assert.Equal(expectedExit, exitCode);
        var written = stdout.ToString() + stderr.ToString();
        Assert.DoesNotContain('\u001b', written);
        Assert.DoesNotContain('\r', written);
        Assert.Contains(@"\x1B[2J\x0Dhidden", written, StringComparison.Ordinal);
    }

    private (int ExitCode, string Stdout, string Stderr) Mode(string ruleId, string mode)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            AstGrep = new Tenet.Checks.AstGrep.AstGrepPaths(
                Path.Combine(configFolder, "no-ast-grep"), Path.Combine(configFolder, "no-sgconfig.yml")),
        };
        var exitCode = CompositionRoot.Run(["rule", "mode", ruleId, mode], environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(repository.Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private async Task MigrateAsync() =>
        Assert.True((await new MigrationRunner(repository.Connections, new SystemClock(), TenetMigrations.CreateReader().Read()).MigrateAsync(Token)).IsSuccess);

    private sealed class FixedChange(RuleModeChangeReport report) : IRuleModeChange
    {
        public Task<Result<RuleModeChangeReport>> SetAsync(string ruleId, RuleMode mode, RuleModeActor actor, CancellationToken cancellationToken) =>
            Task.FromResult(Result<RuleModeChangeReport>.Success(report));
    }
}
