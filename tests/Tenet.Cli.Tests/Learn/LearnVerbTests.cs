using Tenet.Agent.Learning;
using Tenet.Cli.Tests.Capture;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Learn;

/// <summary>
/// <c>tenet learn [--detach]</c> (SPEC.md §2, §9 "Run order and output", §9.1; DECISIONS P2-23, P2-32) through the CLI's
/// composition root, with a scripted fake LLM (R-TEST-4) and a user config in a temp folder, never the real one.
/// </summary>
public sealed class LearnVerbTests : IDisposable
{
    private const string OllamaConfig =
        "version: 1\nllm:\n  provider: ollama\n  small_model: small-model\n  strong_model: strong-model\n  call_budget: 10\n";

    private const string C1Yes = "{\"isCorrection\":true,\"ruleStatement\":\"Use const or let, never var.\",\"confidence\":0.9}";
    private const string C2New = "{\"RuleStatement\":\"Use const or let, never var.\",\"ClusterId\":null}";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly ScriptedLearnLlm llm = new();
    private readonly RecordingStarter starter = new();

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // DECISIONS P2-32 (c), (d): provider none is checked first; nothing else runs, no lease, no cost line.
    [Fact]
    public void Learn_WithProviderNone_ReportsLearningIsOff_AndExitsZero()
    {
        UserConfig("version: 1\nllm:\n  provider: none\n");

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal((0, LearnMessages.LearningOff + "\n", ""), (exitCode, stdout, stderr));
        Assert.False(llm.Created);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // SPEC.md §10 FR-5, FR-6 through the verb: the chat correction of the fixture transcript is found (C1), clustered
    // (C2), the run prints its summary and ends with the cost line.
    [Fact]
    public async Task FR05_Learn_FindsAndClustersTheFixtureCorrection_AndEndsWithTheCostLine()
    {
        UserConfig(OllamaConfig);
        await CaptureFixtureSessionAsync();
        llm.Reply(C1Yes, inputTokens: 120, outputTokens: 30).Reply(C2New, inputTokens: 200, outputTokens: 20);

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Equal(
            "tenet: learn: 0 silent and 1 chat correction(s) found; 1 clustered, 0 cluster(s) proposed.\n"
            + "tenet: LLM usage: 2 call(s) made, 0 answered from the cache; tokens: 320 input, 0 cache read, 0 cache write, 50 output.\n",
            stdout);
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM corrections WHERE source = 'chat' AND cluster_id IS NOT NULL;"));
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM clusters WHERE status = 'open';"));
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM leases;"));
        Assert.Contains(LearnMessages.CostLine(new LlmUsageTotals(2, 0, new(320, 0, 0, 50))), ReadLogs(), StringComparison.Ordinal);
    }

    // R-LLM-6, DECISIONS P2-23: a used-up budget is a clean stop (exit 0); clustering does not run; the cost line ends it.
    [Fact]
    public async Task Learn_WhenTheBudgetIsUsedUp_StopsCleanly_ExitsZero_AndPrintsTheCostLine()
    {
        UserConfig(OllamaConfig.Replace("call_budget: 10", "call_budget: 1", StringComparison.Ordinal));
        await CaptureFixtureSessionAsync();
        llm.Reply(C1Yes);

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.EndsWith("tenet: LLM usage: 1 call(s) made, 0 answered from the cache; tokens: 0 input, 0 cache read, 0 cache write, 0 output.\n", stdout, StringComparison.Ordinal);
        Assert.Equal(1, llm.Requests);
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM corrections WHERE cluster_id IS NULL;"));
    }

    // DECISIONS P2-31 (a), P2-32 (d): refused corrections let clustering finish, then the run exits 1.
    [Fact]
    public async Task Learn_WhenACorrectionIsRefused_ExitsOne_SaysSo_AndStillEndsWithTheCostLine()
    {
        UserConfig(OllamaConfig);
        await CaptureFixtureSessionAsync();
        llm.Reply(C1Yes).Reply("not json").Reply("not json").Reply("not json");

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal(1, exitCode);
        Assert.Equal(LearnMessages.Refused(1) + "\n", stderr);
        Assert.StartsWith("tenet: learn: 0 silent and 1 chat correction(s) found; 0 clustered", stdout, StringComparison.Ordinal);
        Assert.EndsWith("tenet: LLM usage: 4 call(s) made, 0 answered from the cache; tokens: 0 input, 0 cache read, 0 cache write, 0 output.\n", stdout, StringComparison.Ordinal);
    }

    // DECISIONS P2-23: a failed LLM request stops the run, exit 1, work kept, cost line printed.
    [Fact]
    public async Task Learn_WhenAnLlmRequestFails_ExitsOne_AndPrintsTheCostLine()
    {
        UserConfig(OllamaConfig);
        await CaptureFixtureSessionAsync();
        llm.Throw(new HttpRequestException("no route"));

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal(1, exitCode);
        Assert.StartsWith("tenet: learn failed: ", stderr, StringComparison.Ordinal);
        Assert.Equal("tenet: LLM usage: 1 call(s) made, 0 answered from the cache; tokens: 0 input, 0 cache read, 0 cache write, 0 output.\n", stdout);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM leases;"));
    }

    // SPEC.md §9: a second learn while a live lease is held exits 0 at once.
    [Fact]
    public async Task Learn_WhileAnotherRunHoldsTheLease_ExitsZero_AndSaysItIsAlreadyRunning()
    {
        UserConfig(OllamaConfig);
        Assert.Equal(0, Learn().ExitCode);
        var future = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        await ExecuteAsync($"INSERT INTO leases (name, holder, expires_at) VALUES ('learn', 'ffffffffffffffffffffffffffffffff', '{future}');");

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal((0, LearnMessages.AlreadyRunning + "\n", ""), (exitCode, stdout, stderr));
        Assert.Contains("already running", ReadLogs(), StringComparison.Ordinal);
    }

    // DECISIONS P2-23: the database locked while the lease is taken is exit 1.
    [Fact]
    public async Task Learn_WhenTheDatabaseIsLocked_ExitsOne()
    {
        UserConfig(OllamaConfig);
        Assert.Equal(0, Learn().ExitCode);
        await using var holder = await repository.Connections.OpenAsync(CaptureRepository.Token);
        await using var writeLock = holder.BeginTransaction(deferred: false);

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal((1, ""), (exitCode, stdout));
        Assert.StartsWith("tenet: learn failed: ", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Learn_OutsideATenetRepository_IsExitTwo()
    {
        UserConfig(OllamaConfig);
        using var bare = CaptureRepository.Create(config: null);

        var (exitCode, _, stderr) = Learn(bare.Root);

        Assert.Equal(2, exitCode);
        Assert.Contains("no Tenet repository here", stderr, StringComparison.Ordinal);
    }

    // DECISIONS P2-32 (h): no user config means learning is off, as with provider none: exit 0, nothing opened.
    [Fact]
    public void Learn_WithoutAUserConfig_ReportsLearningIsOff_AndExitsZero()
    {
        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal((0, LearnMessages.LearningOff + "\n", ""), (exitCode, stdout, stderr));
        Assert.False(llm.Created);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // A user config that exists but is invalid stays a config error (exit 2). A detached run has no output, so the failure
    // is also logged (DECISIONS P2-32 (h)).
    [Fact]
    public void Learn_WithAnInvalidUserConfig_IsExitTwo_AndTheFailureIsLogged()
    {
        UserConfig("version: 1\nunknown_key: 1\n");

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet: learn failed: ", stderr, StringComparison.Ordinal);
        Assert.Contains("tenet learn failed: " + stderr["tenet: learn failed: ".Length..].TrimEnd(), ReadLogs(), StringComparison.Ordinal);
    }

    // DECISIONS P2-32 (h): a repository the graph cannot open (here an invalid repo config) is logged too.
    [Fact]
    public void Learn_WithAnInvalidRepoConfig_IsExitTwo_AndTheFailureIsLogged()
    {
        UserConfig(OllamaConfig);
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), "version: 1\nunknown_repo_key: 1\n");

        var (exitCode, _, stderr) = Learn();

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: learn failed: ", stderr, StringComparison.Ordinal);
        Assert.Contains("tenet learn failed: " + stderr["tenet: learn failed: ".Length..].TrimEnd(), ReadLogs(), StringComparison.Ordinal);
    }

    // Owner decision 2026-12-12 (DECISIONS G3-a): a database that is a link is refused, exit 2, and nothing is written
    // through it (a junction on Windows, a symbolic link elsewhere).
    [Fact]
    public void Learn_WithALinkedDatabase_IsExitTwo()
    {
        UserConfig(OllamaConfig);
        var outside = Directory.CreateDirectory(Path.Combine(Directory.GetParent(repository.Root)!.FullName, "outside")).FullName;
        Init.TestLinks.Directory(repository.DatabasePath, outside);
        try
        {
            var (exitCode, stdout, stderr) = Learn();

            Assert.Equal((2, ""), (exitCode, stdout));
            Assert.StartsWith("tenet: learn failed: ", stderr, StringComparison.Ordinal);
            Assert.Contains("is a link", stderr, StringComparison.Ordinal);
            Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
        }
        finally
        {
            // Removes the link itself, never its target, even when an assertion above failed.
            Directory.Delete(repository.DatabasePath);
        }
    }

    // DECISIONS P2-32 (f): a run whose lease another learn took over (as stale) stops at its next renewal, exit 1, and
    // still ends with the cost line.
    [Fact]
    public async Task Learn_WhenItsLeaseIsTakenOver_ExitsOne_AndPrintsTheCostLine()
    {
        UserConfig(OllamaConfig);
        await CaptureFixtureSessionAsync();
        llm.ReplyAfter(() => ExecuteAsync("UPDATE leases SET holder = 'ffffffffffffffffffffffffffffffff';"), C1Yes);

        var (exitCode, stdout, stderr) = Learn();

        Assert.Equal(1, exitCode);
        Assert.StartsWith("tenet: learn failed: Another tenet learn took over", stderr, StringComparison.Ordinal);
        Assert.Equal("tenet: LLM usage: 1 call(s) made, 0 answered from the cache; tokens: 0 input, 0 cache read, 0 cache write, 0 output.\n", stdout);
        Assert.Equal(1, llm.Requests);
    }

    // A provider whose key is missing is a config error (SPEC.md §5.1): exit 2.
    [Fact]
    public void Learn_WhenTheLlmClientsCannotBeMade_IsExitTwo()
    {
        UserConfig(OllamaConfig);
        llm.CreateFailure = new Error(ErrorCode.ConfigInvalid, "No API key.");

        var (exitCode, _, stderr) = Learn();

        Assert.Equal(2, exitCode);
        Assert.Equal("tenet: learn failed: No API key.\n", stderr);
        Assert.Contains("No API key.", ReadLogs(), StringComparison.Ordinal);
    }

    // DECISIONS P2-32 (d): --detach checks .tenet/, starts `tenet learn` in the repository root and exits 0.
    [Fact]
    public void LearnDetach_StartsLearnInTheBackground_FromTheRepositoryRoot()
    {
        var below = Directory.CreateDirectory(Path.Combine(repository.Root, "src")).FullName;

        var (exitCode, stdout, stderr) = Learn(below, "--detach");

        Assert.Equal((0, LearnMessages.StartedInBackground + "\n", ""), (exitCode, stdout, stderr));
        var call = Assert.Single(starter.Calls);
        Assert.Equal(["learn"], call.Arguments);
        Assert.Equal(repository.Root, call.WorkingDirectory);
        Assert.False(llm.Created);
    }

    [Fact]
    public void LearnDetach_WhenTheStartFails_IsExitOne()
    {
        starter.Outcome = Result.Failure(new Error(ErrorCode.ProcessStartFailed, "Could not start."));

        var (exitCode, stdout, stderr) = Learn(repository.Root, "--detach");

        Assert.Equal((1, "", "tenet: learn failed: Could not start.\n"), (exitCode, stdout, stderr));
    }

    [Fact]
    public void LearnDetach_OutsideATenetRepository_IsExitTwo_AndStartsNothing()
    {
        using var bare = CaptureRepository.Create(config: null);

        var (exitCode, _, _) = Learn(bare.Root, "--detach");

        Assert.Equal(2, exitCode);
        Assert.Empty(starter.Calls);
    }

    private void UserConfig(string yaml)
    {
        var folder = Directory.CreateDirectory(Path.Combine(configFolder, "tenet")).FullName;
        File.WriteAllText(Path.Combine(folder, "config.yml"), yaml);
    }

    // The fixture transcript holds one user message after an AI edit: the session is captured through session-start.
    private async Task CaptureFixtureSessionAsync()
    {
        repository.WriteFixtureTranscript();
        Assert.Equal(0, repository.Hook("claude-code", "session-start", repository.Payload("SessionStart", ",\"source\":\"startup\"")).ExitCode);
        Assert.NotEqual(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await repository.Connections.OpenAsync(CaptureRepository.Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(CaptureRepository.Token);
    }

    private string ReadLogs()
    {
        var logs = Path.Combine(repository.Root, ".tenet", "logs");
        return Directory.Exists(logs)
            ? string.Concat(Directory.EnumerateFiles(logs).Select(path =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }))
            : "";
    }

    private (int ExitCode, string Stdout, string Stderr) Learn(string? workingDirectory = null, params string[] options)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory ?? repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null));
        var exitCode = CompositionRoot.Run(["learn", .. options], environment, llm, starter);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
