using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// <c>tenet sync</c> (SPEC.md §2) through the CLI's composition root, one test per exit code of SPEC.md §4 it can give.
/// </summary>
public sealed class SyncVerbTests : IDisposable
{
    private static readonly string NoFolder = Path.Combine(Path.GetTempPath(), "tenet-tests-no-config-" + Guid.NewGuid().ToString("N"));

    private readonly CaptureRepository repository = CaptureRepository.Create();

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose() => repository.Dispose();

    // Exit 0: the stored sessions' unread lines and the commits since the last recorded one are stored.
    [Fact]
    public async Task FR01_Sync_ReadsUnreadLinesAndNewCommits_ExitsZero()
    {
        // Set-up without a hook (its time box depends on the machine): sync records the first commit, and the session
        // is registered straight in the store.
        Sync(repository.Root);
        await repository.RegisterSessionAsync();
        repository.WriteFixtureTranscript();
        var second = repository.Commit("a.ts", "let a;\n", "second");
        var third = repository.Commit("b.ts", "let b;\n", "third");

        var (exitCode, stdout, stderr) = Sync(repository.Root);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stderr);
        Assert.Equal("tenet: synced: 1 session(s) with new transcript lines, 2 new commit(s) recorded.\n", stdout.ReplaceLineEndings("\n"));
        Assert.Equal(7L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
        Assert.Equal(3L, await repository.ScalarAsync("SELECT COUNT(*) FROM commits;"));
        Assert.Equal(2L, await repository.ScalarAsync($"SELECT COUNT(*) FROM commits WHERE sha IN ('{second}', '{third}');"));
    }

    // Owner decision 2026-11-26: on an empty database plain sync records HEAD only (older history is --history).
    [Fact]
    public async Task FR01_Sync_OnAnEmptyDatabase_RecordsHeadOnly()
    {
        repository.Commit("a.ts", "let a;\n", "second");
        var head = repository.Commit("b.ts", "let b;\n", "third");

        var (exitCode, _, _) = Sync(repository.Root);

        Assert.Equal(0, exitCode);
        Assert.Equal(head, await repository.ScalarAsync("SELECT sha FROM commits;"));
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    [Fact]
    public void FR01_SyncAgain_StoresNothingNew()
    {
        Sync(repository.Root);

        var (exitCode, stdout, _) = Sync(repository.Root);

        Assert.Equal(0, exitCode);
        Assert.Contains("0 session(s) with new transcript lines, 0 new commit(s) recorded", stdout, StringComparison.Ordinal);
    }

    // SPEC.md §7.1 (owner decision 2026-11-26): a repository with no commit yet has nothing to record; exit 0.
    [Fact]
    public async Task FR01_Sync_InARepositoryWithNoCommit_ExitsZero_AndRecordsNothing()
    {
        using var empty = CaptureRepository.Create(withCommit: false);

        var (exitCode, stdout, stderr) = Sync(empty.Root);

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Contains("0 new commit(s) recorded", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await empty.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    // Exit 2 (SPEC.md §5.7, §7.1): a tenet.db that git tracks is refused like a config error; nothing is written.
    [Fact]
    public void Sync_WithATenetDbTrackedByGit_ExitsTwo()
    {
        Sync(repository.Root);
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "plant a database");

        var (exitCode, _, stderr) = Sync(repository.Root);

        Assert.Equal(2, exitCode);
        Assert.Contains("tracked by git", stderr, StringComparison.Ordinal);
    }

    // Exit 2: not inside a repository that has .tenet/ (a usage or config error).
    [Fact]
    public void Sync_OutsideATenetRepository_ExitsTwo()
    {
        using var plain = CaptureRepository.Create(config: null);

        var (exitCode, stdout, stderr) = Sync(plain.Root);

        Assert.Equal(2, exitCode);
        Assert.Equal("", stdout);
        Assert.StartsWith("tenet: no Tenet repository here", stderr, StringComparison.Ordinal);
    }

    // Exit 2: a config error (FR-19: an llm section in the repo config).
    [Fact]
    public void Sync_WithAForbiddenRepoConfig_ExitsTwo()
    {
        using var broken = CaptureRepository.Create(config: "version: 1\nllm:\n  provider: openai\n");

        var (exitCode, _, stderr) = Sync(broken.Root);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: sync failed: ", stderr, StringComparison.Ordinal);
    }

    // Exit 2: an option sync does not have is a usage error.
    [Fact]
    public void Sync_WithAnUnknownOption_ExitsTwo()
    {
        var (exitCode, _, stderr) = Sync(repository.Root, "--no-such-option");

        Assert.Equal(2, exitCode);
        Assert.Contains("--no-such-option", stderr, StringComparison.Ordinal);
    }

    // Exit 1: the request could not be done (the database stayed locked past the CLI's busy timeout).
    [Fact(Timeout = 60_000)]
    public async Task Sync_WhileTheDatabaseStaysLocked_ExitsOne()
    {
        // A registered session with unread lines, so sync has to write.
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")); // registers the session; the first call runs no git (no database yet)
        repository.WriteFixtureTranscript();
        (int ExitCode, string Stdout, string Stderr) result;
        await using (var holder = await repository.Connections.OpenAsync(Token))
        await using (holder.BeginTransaction(deferred: false))
        {
            result = await Task.Run(() => Sync(repository.Root), Token);
        }

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("locked", result.Stderr, StringComparison.Ordinal);
    }

    private static (int ExitCode, string Stdout, string Stderr) Sync(string workingDirectory, params string[] options)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        // The user config folders are never read by sync; they point at a folder that does not exist (R-TEST-4).
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), NoFolder, NoFolder, NoFolder);
        var exitCode = CompositionRoot.Run(["sync", .. options], new CliEnvironment(stdout, stderr, workingDirectory, folders));
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
