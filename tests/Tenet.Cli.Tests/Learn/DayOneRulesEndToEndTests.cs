using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Learn;

/// <summary>
/// SPEC.md §10 FR-23 end to end (§7.18): a repository whose Claude Code history already holds the same chat correction
/// in three sessions gets a proposed rule on its first day: <c>tenet init</c> imports the history (no LLM call), then
/// <c>tenet learn</c>, with the scripted fake LLM (R-TEST-4), finds, clusters and generates it. Nothing is approved.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DayOneRulesEndToEndTests : IDisposable
{
    private const string OllamaConfig =
        "version: 1\nllm:\n  provider: ollama\n  small_model: small-model\n  strong_model: strong-model\n  call_budget: 20\n";

    private const string C1Yes = "{\"isCorrection\":true,\"ruleStatement\":\"Use const or let, never var.\",\"confidence\":0.9}";

    private const string C3NoVar =
        "{\"Id\":\"no-var\",\"Summary\":\"Declare variables with const or let.\",\"Rationale\":\"var is function scoped.\","
        + "\"Language\":\"typescript\",\"FilesGlobs\":[\"**/*.ts\"],\"Message\":\"Use const or let.\"}";

    // In tree-sitter-typescript a var declaration is a variable_declaration; let and const are lexical_declaration.
    private const string C4VariableDeclaration = "{\"RuleObject\":\"kind: variable_declaration\"}";

    private static readonly string[] Sessions =
    [
        "1b2c3d4e-0000-4000-8000-000000000001",
        "1b2c3d4e-0000-4000-8000-000000000002",
        "1b2c3d4e-0000-4000-8000-000000000003",
    ];

    private readonly CaptureRepository repository = CaptureRepository.Create(config: null);
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly ScriptedLearnLlm llm = new();
    private readonly RecordingStarter starter = new();

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    [Fact]
    public async Task FR23_FromHistoryToAProposal_InitImportsTheHistory_AndLearnProposesTheRule()
    {
        Directory.CreateDirectory(Path.Combine(configFolder, "tenet"));
        File.WriteAllText(Path.Combine(configFolder, "tenet", "config.yml"), OllamaConfig);
        for (var index = 0; index < Sessions.Length; index++)
        {
            WriteHistorySession(Sessions[index], $"sum{index + 1}.ts");
        }

        var init = Run(["init"], terminal: true, answer: "y\n");

        Assert.True(init.ExitCode == 0, init.Stdout + init.Stderr);
        Assert.Contains("tenet: history: 3 transcript(s) imported", init.Stdout, StringComparison.Ordinal);
        Assert.Contains("run tenet learn", init.Stdout, StringComparison.Ordinal);
        Assert.Equal(0, llm.Requests);
        Assert.Equal(3L, await repository.ScalarAsync("SELECT COUNT(DISTINCT session_id) FROM ai_edits WHERE source = 'history';"));

        llm.Reply(C1Yes).Reply(C1Yes).Reply(C1Yes)
            .Reply(C2("Use const or let, never var.", clusterId: null))
            .Reply(C2("Use const or let, never var.", clusterId: 1))
            .Reply(C2("Use const or let, never var.", clusterId: 1))
            .Reply(C3NoVar).Reply(C4VariableDeclaration);

        var learn = Run(["learn"], terminal: false, answer: "");

        Assert.True(learn.ExitCode == 0, learn.Stdout + learn.Stderr);
        Assert.Contains(
            "tenet: learn: 0 silent and 3 chat correction(s) found; 3 clustered, 1 cluster(s) proposed.\n"
            + "tenet: learn: 1 candidate(s) proposed, 0 cluster(s) closed as not expressible.\n",
            learn.Stdout,
            StringComparison.Ordinal);
        Assert.Equal(3L, await repository.ScalarAsync("SELECT independent_size FROM clusters WHERE status = 'proposed';"));
        Assert.Equal("no-var", await repository.ScalarAsync("SELECT rule_id FROM rule_candidates WHERE status = 'proposed';"));

        // Hard rule 12: a proposal waits for the developer; nothing is approved or written to .tenet/rules.
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM rule_candidates WHERE status <> 'proposed';"));
        Assert.False(Directory.Exists(Path.Combine(repository.Root, ".tenet", "rules"))
            && Directory.EnumerateFileSystemEntries(Path.Combine(repository.Root, ".tenet", "rules")).Any());
    }

    private static string C2(string statement, long? clusterId) =>
        "{\"RuleStatement\":\"" + statement + "\",\"ClusterId\":" + (clusterId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null") + "}";

    // The recorded var-to-let correction as a transcript of session <paramref name="sessionId"/> that no hook has seen,
    // with its file renamed, so each session's user message and edits differ (no answer comes from the result cache).
    private void WriteHistorySession(string sessionId, string file)
    {
        var path = repository.HistoryTranscriptPath(sessionId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var text = ClaudeCodeTranscriptFixtures.ReadMovedTo("var-to-let-correction.jsonl", repository.Root)
            .Replace(CaptureRepository.SessionId, sessionId, StringComparison.Ordinal)
            .Replace("sum.ts", file, StringComparison.Ordinal);
        File.WriteAllText(path, text);
    }

    private (int ExitCode, string Stdout, string Stderr) Run(string[] args, bool terminal, string answer)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            AstGrep = DoctorRun.PinnedAstGrep,
            Input = new StringReader(answer),
            IsTerminal = terminal,
        };
        var exitCode = CompositionRoot.Run(args, environment, llm, starter);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
