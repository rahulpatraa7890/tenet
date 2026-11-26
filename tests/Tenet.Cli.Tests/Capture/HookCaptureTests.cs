using System.Text;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// T1.13: the capture hooks end to end through the slim composition root, on a real temp git repository with a fake
/// transcript (SPEC.md §3.1, §7.1, §7.9). Each event exits 0 with no output; every expected failure fails open (§4.2).
/// </summary>
public sealed class HookCaptureTests : IDisposable
{
    private const string TranscriptModel = "claude-haiku-5-5";

    // Built from parts so no secret-looking literal sits in the source.
    private static readonly string AwsKey = "AKIA" + new string('Q', 16);

    private readonly CaptureRepository repository = CaptureRepository.Create();

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose() => repository.Dispose();

    // SPEC.md §3.1, §7.9 step 2: session-start registers the session with the payload's model first, then runs a sync
    // that is time-boxed by the hook budget. That sync runs several git processes, so on a slow or loaded machine it may
    // run out of time; the hook then fails open (§3.3, §4.2) and the next sync records the commit. Both outcomes are
    // allowed; the registration is done either way.
    [Fact]
    public async Task FR01_FR13_SessionStart_RegistersTheSessionWithThePayloadModel_ThenSyncsWithinTheBudget()
    {
        var (exitCode, stdout, stderr) = repository.Hook(
            "claude-code", "session-start", repository.Payload("SessionStart", ",\"source\":\"startup\",\"model\":\"claude-sonnet-5\""));

        Assert.Equal("", stdout);
        Assert.Equal("claude-sonnet-5", await repository.ScalarAsync("SELECT model FROM sessions;"));
        Assert.Equal("active", await repository.ScalarAsync("SELECT status FROM sessions;"));
        Assert.Equal(repository.TranscriptPath, await repository.ScalarAsync("SELECT transcript_path FROM sessions;"));
        if (exitCode == 0)
        {
            Assert.Equal("", stderr);
            Assert.Equal(repository.Git("rev-parse", "HEAD").Trim(), await repository.ScalarAsync("SELECT sha FROM commits;"));
        }
        else
        {
            Assert.Equal(1, exitCode);
            Assert.StartsWith("tenet: hook stopped: it did not finish within", stderr, StringComparison.Ordinal);
        }
    }

    // SPEC.md §7.9 step 5: no model anywhere yet (the real SessionStart payload had none).
    [Fact]
    public async Task FR13_SessionStart_WithoutAModel_StoresUnknown()
    {
        repository.Hook("claude-code", "session-start", repository.Payload("SessionStart", ",\"source\":\"startup\""));

        Assert.Equal("unknown", await repository.ScalarAsync("SELECT model FROM sessions;"));
    }

    // FR-1, FR-2: post-tool-use ingests the transcript's new lines; §7.9 step 3: the transcript names the model.
    [Fact]
    public async Task FR01_FR02_FR13_PostToolUse_IngestsTheTranscript_AndTakesTheModelFromIt()
    {
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")); // registers the session (no git, so no time box)
        repository.WriteFixtureTranscript();

        var result = repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse", ",\"tool_name\":\"Write\""));

        Assert.Equal((0, "", ""), result);
        Assert.Equal(7L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
        Assert.Equal("src/sum.ts", await repository.ScalarAsync("SELECT DISTINCT file FROM ai_edits;"));
        Assert.Equal(TranscriptModel, await repository.ScalarAsync("SELECT model FROM sessions;"));
    }

    // Tenet set up mid-session: the first hook call of a session registers it (no session-start seen).
    [Fact]
    public async Task FR01_PostToolUse_OfASessionNotYetRegistered_RegistersAndIngestsIt()
    {
        repository.WriteFixtureTranscript();

        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));

        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
    }

    // FR-1: the same lines delivered by two hook calls are stored once.
    [Fact]
    public async Task FR01_TwoHookCalls_StoreEachLineOnce()
    {
        repository.WriteFixtureTranscript();

        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));

        Assert.Equal(7L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
    }

    // SPEC.md §3.1, §7.9 step 1: a model switch names the new model (documented payload: from_model, to_model).
    [Fact]
    public async Task FR13_ModelSwitch_StoresTheNewModel()
    {
        repository.WriteFixtureTranscript();
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));

        var result = repository.Hook(
            "claude-code", "model-switch", repository.Payload("PostModelSwitch", ",\"from_model\":\"claude-haiku-5-5\",\"to_model\":\"claude-opus-5-5\""));

        Assert.Equal((0, "", ""), result);
        Assert.Equal("claude-opus-5-5", await repository.ScalarAsync("SELECT model FROM sessions;"));
    }

    // SPEC.md §7.9: the payload model wins only in its own call; a later call keeps it until the transcript names another.
    [Fact]
    public async Task FR13_AfterAModelSwitch_ALaterCallWithNoNewAssistantLine_KeepsTheSwitchedModel()
    {
        repository.WriteFixtureTranscript();
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));
        repository.Hook("claude-code", "model-switch", repository.Payload("PostModelSwitch", ",\"to_model\":\"claude-opus-5-5\""));

        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));

        Assert.Equal("claude-opus-5-5", await repository.ScalarAsync("SELECT model FROM sessions;"));
    }

    // SPEC.md §3.1: Stop ingests the rest and closes the session; a later call of the same session opens it again.
    [Fact]
    public async Task FR01_Stop_IngestsTheRest_AndEndsTheSession_ALaterCallReopensIt()
    {
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")); // registers the session (no git, so no time box)
        repository.WriteFixtureTranscript();

        var result = repository.Hook("claude-code", "stop", repository.Payload("Stop", ",\"stop_hook_active\":false"));

        Assert.Equal((0, "", ""), result);
        Assert.Equal(7L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
        Assert.Equal("ended", await repository.ScalarAsync("SELECT status FROM sessions;"));
        Assert.NotNull(await repository.ScalarAsync("SELECT ended_at FROM sessions WHERE ended_at IS NOT NULL;"));

        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));
        Assert.Equal("active", await repository.ScalarAsync("SELECT status FROM sessions;"));
    }

    // SPEC.md §7.1 step 3: a missing transcript is normal; the hook still exits 0.
    [Fact]
    public async Task FR01_MissingTranscript_IsNoError()
    {
        var result = repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));

        Assert.Equal((0, "", ""), result);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
    }

    // SPEC.md §3.1: post-commit records the commit just made.
    [Fact]
    public async Task FR01_PostCommit_RecordsTheNewCommit()
    {
        var sha = repository.Commit("src.ts", "let a = 1;\n", "add src");

        var result = repository.Hook("git", "post-commit", []);

        Assert.Equal((0, "", ""), result);
        Assert.Equal(sha, await repository.ScalarAsync("SELECT sha FROM commits;"));
        Assert.Equal("add src", await repository.ScalarAsync("SELECT message FROM commits;"));
    }

    // FR-15, R-SEC-1: secrets in the transcript and in a commit are redacted before they are stored.
    [Fact]
    public async Task FR15_SecretsInTheTranscriptAndInACommit_AreNotStored()
    {
        repository.WriteFixtureTranscript();
        repository.AppendTranscript(
            "{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"my key is " + AwsKey + "\"},\"timestamp\":\"2026-11-25T10:30:00.000Z\"}");
        repository.Commit("notes.txt", "x\n", "rotate " + AwsKey);

        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));
        repository.Hook("git", "post-commit", []);

        var dump = await repository.DumpAsync();
        Assert.DoesNotContain(AwsKey, dump, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:aws-key]", dump, StringComparison.Ordinal);
    }

    // SPEC.md §7.1 step 2: a repository without .tenet/ is left alone; nothing is created.
    [Fact]
    public void FR01_ARepositoryWithoutDotTenet_IsLeftAlone()
    {
        using var plain = CaptureRepository.Create(config: null);

        var hook = plain.Hook("claude-code", "session-start", plain.Payload("SessionStart"));
        var commit = plain.Hook("git", "post-commit", []);

        Assert.Equal((0, "", ""), hook);
        Assert.Equal((0, "", ""), commit);
        Assert.False(Directory.Exists(Path.Combine(plain.Root, ".tenet")));
    }

    // The hook's cwd may be a folder inside the repository.
    [Fact]
    public async Task FR01_CwdInASubfolder_FindsTheRepository()
    {
        var sub = Directory.CreateDirectory(Path.Combine(repository.Root, "src", "deep")).FullName;
        var payload = Encoding.UTF8.GetString(repository.Payload("SessionStart"))
            .Replace(JsonOf(repository.Root), JsonOf(sub), StringComparison.Ordinal);

        repository.Hook("claude-code", "session-start", Encoding.UTF8.GetBytes(payload));

        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    // SPEC.md §4.2: an unusable repo config fails open (exit 1, one line on stderr) and stores nothing.
    [Fact]
    public void ARepoConfigError_FailsOpen_WithAOneLineWarning()
    {
        using var broken = CaptureRepository.Create(config: "version: 1\nllm:\n  provider: openai\n");

        var (exitCode, stdout, stderr) = broken.Hook("claude-code", "post-tool-use", broken.Payload("PostToolUse"));

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.StartsWith("tenet: hook stopped: ", stderr, StringComparison.Ordinal);
        Assert.Single(stderr.TrimEnd('\n').Split('\n'));
        Assert.False(File.Exists(broken.DatabasePath));
    }

    // git post-commit fails open with exit 0 (a non-zero exit there is harmless, but §4.2 keeps git hooks at 0).
    [Fact]
    public void ARepoConfigError_AtPostCommit_ExitsZeroWithAWarning()
    {
        using var broken = CaptureRepository.Create(config: "version: 2\n");

        var (exitCode, _, stderr) = broken.Hook("git", "post-commit", []);

        Assert.Equal(0, exitCode);
        Assert.StartsWith("tenet: hook stopped: ", stderr, StringComparison.Ordinal);
    }

    // SPEC.md §3.3, §5.2: checks.timeout_ms lowers the hook budget; the work stops 200 ms before it ends. With 100 ms
    // there is no time left at all, so the hook fails open at once, naming the setting.
    [Fact]
    public void ChecksTimeoutMs_LowersTheBudget_AndTheHookFailsOpen()
    {
        using var hurried = CaptureRepository.Create(config: "version: 1\nchecks:\n  timeout_ms: 100\n");

        var (exitCode, _, stderr) = hurried.Hook("claude-code", "post-tool-use", hurried.Payload("PostToolUse"));

        Assert.Equal(1, exitCode);
        Assert.Contains("checks.timeout_ms (100 ms)", stderr, StringComparison.Ordinal);
    }

    // SPEC.md §5.7: a database another process keeps locked fails the hook open with a warning (DatabaseBusy).
    [Fact]
    public async Task ALockedDatabase_FailsOpen()
    {
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")); // registers the session (no git, so no time box)
        repository.WriteFixtureTranscript();

        (int ExitCode, string Stdout, string Stderr) result;
        await using (var holder = await repository.Connections.OpenAsync(Token))
        await using (holder.BeginTransaction(deferred: false))
        {
            result = repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse"));
        }

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("locked", result.Stderr, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
    }

    // R-SEC-6, SPEC.md §7.13: git calls use an empty attributes file Tenet owns inside .tenet/.
    [Fact]
    public void PostCommit_CreatesTheEmptyAttributesFile()
    {
        repository.Hook("git", "post-commit", []);

        Assert.Equal(0, new FileInfo(Path.Combine(repository.Root, ".tenet", "empty-attributes")).Length);
    }

    private static string JsonOf(string value) =>
        System.Text.Json.JsonEncodedText.Encode(value, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
}
