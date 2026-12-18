using System.Runtime.InteropServices;
using Tenet.Checks.AstGrep;
using Tenet.Cli.Tests.Init;
using Tenet.Cli.Tests.RuleFiles;
using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.RuleTest;

// `tenet rule test [<rule-id>]` through the command line with the real pinned ast-grep (SPEC.md §2, §4, §5.4; FR-18;
// DECISIONS P3-3 e): one line per rule, cases by list and index, exit 0 / 1 / 2 / 3.
[Trait("Category", "Integration")]
public sealed class RuleTestCommandTests : IAsyncLifetime
{
    private const string NoDbOnlyQuery = "pattern: db.$METHOD($$$)";

    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    private static AstGrepPaths PinnedAstGrep
    {
        get
        {
            var tools = Path.Combine(RepositoryRoot.Find(), "tools", "ast-grep");
            return new AstGrepPaths(
                Path.Combine(tools, RuntimeInformation.RuntimeIdentifier, OperatingSystem.IsWindows() ? "ast-grep.exe" : "ast-grep"),
                Path.Combine(tools, "sgconfig.yml"));
        }
    }

    [Fact]
    public void FR18_NoRules_PassesAndSaysSo_ExitZero()
    {
        var (exitCode, output, error) = Run(["rule", "test"]);

        Assert.True(exitCode == 0, output + error);
        Assert.Contains("0 passed, 0 failed", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FR18_ARuleThatPassesItsTests_ExitZero()
    {
        WriteRule("a-rule");

        var (exitCode, output, error) = Run(["rule", "test"]);

        Assert.True(exitCode == 0, output + error);
        Assert.Contains("pass a-rule: 1 valid, 1 invalid cases", output, StringComparison.Ordinal);
        Assert.Contains("1 passed, 0 failed", output, StringComparison.Ordinal);
    }

    // FR-18 acceptance (SPEC.md §10): `tenet rule test` fails when the rule is edited to stop matching an invalid case.
    [Fact]
    public void FR18_ARuleEditedToStopMatchingAnInvalidCase_Fails_ExitOne()
    {
        WriteRule("a-rule");
        Assert.Equal(0, Run(["rule", "test", "a-rule"]).ExitCode);

        repository.Write(".tenet/rules/a-rule.yml", YamlRuleFileStoreTests.RuleText("a-rule").Replace(NoDbOnlyQuery, "pattern: db.insert($$$)", StringComparison.Ordinal));
        var (exitCode, output, _) = Run(["rule", "test", "a-rule"]);

        Assert.Equal(1, exitCode);
        Assert.Contains("fail a-rule: invalid case 1 is not hit", output, StringComparison.Ordinal);
    }

    // R-ERR-5: a case is named by its list and index, never shown.
    [Fact]
    public void FR18_AFailingCase_IsNotEchoed()
    {
        WriteRule("a-rule");
        repository.Write(".tenet/rules/tests/a-rule.test.yml", "id: a-rule\nvalid: [\"db.SECRETVALUE();\"]\ninvalid: [\"db.query(1);\"]\n");

        var (exitCode, output, error) = Run(["rule", "test"]);

        Assert.Equal(1, exitCode);
        Assert.Contains("fail a-rule: valid case 1 is hit", output, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETVALUE", output + error, StringComparison.Ordinal);
    }

    [Fact]
    public void FR18_ARuleWithoutATestFile_AndAnOrphanTestFile_Fail_ExitOne()
    {
        repository.Write(".tenet/rules/a-rule.yml", YamlRuleFileStoreTests.RuleText("a-rule"));
        repository.Write(".tenet/rules/tests/gone-rule.test.yml", RuleTestFileStoreTests.TestText("gone-rule"));

        var (exitCode, output, _) = Run(["rule", "test"]);

        Assert.Equal(1, exitCode);
        Assert.Contains("fail a-rule: no test file .tenet/rules/tests/a-rule.test.yml", output, StringComparison.Ordinal);
        Assert.Contains("fail .tenet/rules/tests/gone-rule.test.yml: no rule file", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FR18_ARuleFileThatDoesNotLoad_IsReported_ExitOne()
    {
        WriteRule("a-rule");
        repository.Write(".tenet/rules/bad-rule.yml", "id: bad-rule\nsgconfig: ../sgconfig.yml\n");

        var (exitCode, output, _) = Run(["rule", "test"]);

        Assert.Equal(1, exitCode);
        Assert.Contains("pass a-rule", output, StringComparison.Ordinal);
        Assert.Contains("fail .tenet/rules/bad-rule.yml: ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FR18_AnUnknownRuleId_ExitOne()
    {
        WriteRule("a-rule");

        var (exitCode, output, _) = Run(["rule", "test", "no-such-rule"]);

        Assert.Equal(1, exitCode);
        Assert.Contains("no-such-rule", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Not/A/Slug")]
    [InlineData("con")]
    public void AnIdThatIsNotASlug_IsAUsageError_ExitTwo(string id)
    {
        var (exitCode, _, error) = Run(["rule", "test", id]);

        Assert.Equal(2, exitCode);
        Assert.Contains("slug", error, StringComparison.Ordinal);
    }

    // DECISIONS G3-b: an id of only digits is not a rule id, and the message says why.
    [Fact]
    public void AnIdOfOnlyDigits_IsAUsageError_ExitTwo_SayingWhy()
    {
        var (exitCode, _, error) = Run(["rule", "test", "2024"]);

        Assert.Equal(2, exitCode);
        Assert.Contains("not only digits", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoIds_AreAUsageError_ExitTwo() => Assert.Equal(2, Run(["rule", "test", "a-rule", "b-rule"]).ExitCode);

    // P3-3 (d): ast-grep missing beside tenet is exit 3 with a message naming it.
    [Fact]
    public void AMissingAstGrep_ExitThree_AndNamesIt()
    {
        WriteRule("a-rule");
        var nowhere = Path.Combine(repository.Outside, "no-install");

        var (exitCode, _, error) = Run(["rule", "test"], new AstGrepPaths(Path.Combine(nowhere, "ast-grep.exe"), Path.Combine(nowhere, "sgconfig.yml")));

        Assert.Equal(3, exitCode);
        Assert.Contains("ast-grep", error, StringComparison.Ordinal);
        Assert.Contains("reinstall", error, StringComparison.Ordinal);
    }

    // P3-3 (d): with nothing to test, ast-grep is not needed.
    [Fact]
    public void NoRules_DoesNotNeedAstGrep()
    {
        var nowhere = Path.Combine(repository.Outside, "no-install");

        var (exitCode, _, _) = Run(["rule", "test"], new AstGrepPaths(Path.Combine(nowhere, "ast-grep.exe"), Path.Combine(nowhere, "sgconfig.yml")));

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void FR18_RuleTest_WritesNothing()
    {
        WriteRule("a-rule");
        var before = repository.Snapshot();

        Run(["rule", "test"]);

        Assert.Equal(before, repository.Snapshot());
        Assert.False(repository.Exists(".tenet/tenet.db"));
    }

    [Fact]
    public void OutsideARepository_ExitOne()
    {
        var outside = Directory.CreateDirectory(Path.Combine(repository.Outside, "plain")).FullName;

        Assert.Equal(1, Run(["rule", "test"], PinnedAstGrep, outside).ExitCode);
    }

    private void WriteRule(string id)
    {
        repository.Write($".tenet/rules/{id}.yml", YamlRuleFileStoreTests.RuleText(id));
        repository.Write($".tenet/rules/tests/{id}.test.yml", RuleTestFileStoreTests.TestText(id));
    }

    private (int ExitCode, string Output, string Error) Run(string[] args, AstGrepPaths? astGrep = null, string? workingDirectory = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), repository.ConfigHome, repository.ConfigHome, repository.ConfigHome);
        var environment = new CliEnvironment(output, error, workingDirectory ?? repository.Root, folders, new ClaudeHome(null, null))
        {
            AstGrep = astGrep ?? PinnedAstGrep,
        };
        var exitCode = CompositionRoot.Run(args, environment);
        return (exitCode, output.ToString(), error.ToString());
    }
}
