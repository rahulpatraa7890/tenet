using Tenet.Cli.Tests.Capture;
using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Learn;

/// <summary>
/// <c>tenet learn --rule "&lt;statement&gt;" [--bad &lt;file&gt;] [--good &lt;file&gt;]</c> before PLAN T3.11b (SPEC.md §2,
/// §7.17; DECISIONS P3-11): the options are parsed and checked, and until the confirmation dialogue exists the run stops
/// with exit 2 before anything is opened or sent. A scripted fake LLM (R-TEST-4) records whether clients were made.
/// </summary>
public sealed class LearnRuleVerbTests : IDisposable
{
    private const string OllamaConfig =
        "version: 1\nllm:\n  provider: ollama\n  small_model: small-model\n  strong_model: strong-model\n  call_budget: 10\n";

    private const string NeedsDialogue =
        "tenet: learn --rule needs its confirmation dialogue, which comes with PLAN T3.11b; nothing was sent.\n";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly ScriptedLearnLlm llm = new();
    private readonly RecordingStarter starter = new();

    public LearnRuleVerbTests()
    {
        var folder = Directory.CreateDirectory(Path.Combine(configFolder, "tenet")).FullName;
        File.WriteAllText(Path.Combine(folder, "config.yml"), OllamaConfig);
    }

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // DECISIONS P3-11 (a), (k): until T3.11b there is no confirmation, so the run stops with exit 2 before any LLM call,
    // with the example files given or not; nothing is opened or stored.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FR22_LearnRule_BeforeTheDialogue_IsExitTwo_AndSendsNothing(bool withExamples)
    {
        var bad = Path.Combine(repository.Root, "bad.ts");
        var good = Path.Combine(repository.Root, "good.ts");
        File.WriteAllText(bad, "db.query(1);\n");
        File.WriteAllText(good, "orders.list();\n");
        string[] options = withExamples
            ? ["--rule", "Route files must not call the database directly.", "--bad", bad, "--good", good]
            : ["--rule", "Route files must not call the database directly."];

        var (exitCode, stdout, stderr) = Learn(repository.Root, options);

        Assert.Equal((2, "", NeedsDialogue), (exitCode, stdout, stderr));
        Assert.False(llm.Created);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // DECISIONS P3-11 (l): the repository is found first.
    [Fact]
    public void FR22_LearnRule_OutsideATenetRepository_IsExitTwo()
    {
        using var bare = CaptureRepository.Create(config: null);

        var (exitCode, _, stderr) = Learn(bare.Root, "--rule", "Use const.");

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
        var (exitCode, _, stderr) = Learn(repository.Root, options);

        Assert.Equal(2, exitCode);
        Assert.Contains(message, stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("Unrecognized", stderr, StringComparison.Ordinal);
        Assert.Empty(starter.Calls);
        Assert.False(llm.Created);
    }

    private (int ExitCode, string Stdout, string Stderr) Learn(string workingDirectory, params string[] options)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory, folders, new ClaudeHome(repository.ClaudeFolder, null));
        var exitCode = CompositionRoot.Run(["learn", .. options], environment, llm, starter);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
