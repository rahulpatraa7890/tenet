using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// <c>tenet sync</c> (SPEC.md §2) through the CLI's composition root, one test per exit code of SPEC.md §4 it can give.
/// </summary>
public sealed class SyncVerbTests : IDisposable
{
    private const string HistorySession = "5f1d7c2a-0b3e-4a6f-9c8d-1e2f3a4b5c6d";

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
        Sync(repository);
        await repository.RegisterSessionAsync();
        repository.WriteFixtureTranscript();
        var second = repository.Commit("a.ts", "let a;\n", "second");
        var third = repository.Commit("b.ts", "let b;\n", "third");

        var (exitCode, stdout, stderr) = Sync(repository);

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

        var (exitCode, _, _) = Sync(repository);

        Assert.Equal(0, exitCode);
        Assert.Equal(head, await repository.ScalarAsync("SELECT sha FROM commits;"));
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    [Fact]
    public void FR01_SyncAgain_StoresNothingNew()
    {
        Sync(repository);

        var (exitCode, stdout, _) = Sync(repository);

        Assert.Equal(0, exitCode);
        Assert.Contains("0 session(s) with new transcript lines, 0 new commit(s) recorded", stdout, StringComparison.Ordinal);
    }

    // SPEC.md §7.1 (owner decision 2026-11-26): a repository with no commit yet has nothing to record; exit 0.
    [Fact]
    public async Task FR01_Sync_InARepositoryWithNoCommit_ExitsZero_AndRecordsNothing()
    {
        using var empty = CaptureRepository.Create(withCommit: false);

        var (exitCode, stdout, stderr) = Sync(empty);

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Contains("0 new commit(s) recorded", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await empty.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    // Exit 2 (SPEC.md §5.7, §7.1): a tenet.db that git tracks is refused like a config error; nothing is written.
    [Fact]
    public void Sync_WithATenetDbTrackedByGit_ExitsTwo()
    {
        Sync(repository);
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "plant a database");

        var (exitCode, _, stderr) = Sync(repository);

        Assert.Equal(2, exitCode);
        Assert.Contains("tracked by git", stderr, StringComparison.Ordinal);
    }

    // Exit 2 (SPEC.md §5.7, §7.1; T1.13 security review): a database committed in a submodule at .tenet is not listed by
    // git, yet it is refused like a tracked one; it is left as it was.
    [Fact]
    public void RSec9_Sync_WithATenetDbInASubmoduleAtDotTenet_ExitsTwo()
    {
        using var victim = CaptureRepository.WithPlantedSubmodule();
        var planted = File.ReadAllBytes(victim.DatabasePath);

        var (exitCode, stdout, stderr) = Sync(victim);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.Contains("submodule or nested repository", stderr, StringComparison.Ordinal);
        Assert.Equal(planted, File.ReadAllBytes(victim.DatabasePath));
    }

    // Exit 2 (SPEC.md §5.7, T1.13 re-review, reproduced with git 2.54.0.windows.1): a database committed as
    // TENET~1/tenet.db lands in .tenet/tenet.db through the 8.3 short name; it is refused and left as it was. Skipped
    // where the test volume gives no 8.3 short names.
    [Fact]
    public void RSec9_Sync_WithADatabaseCommittedThroughTheShortNameOfDotTenet_ExitsTwo()
    {
        Assert.SkipUnless(ShortNameProbe.VolumeGivesShortNames(Path.GetTempPath()), "This volume gives no 8.3 short names (or this is not Windows).");
        using var victim = CaptureRepository.CloneOfAShortNameDatabase();
        Assert.True(File.Exists(victim.DatabasePath), "git must write the database through the short name");
        var planted = File.ReadAllBytes(victim.DatabasePath);

        var (exitCode, stdout, stderr) = Sync(victim);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.Contains("TENET~1/tenet.db is tracked by git", stderr, StringComparison.Ordinal);
        Assert.Equal(planted, File.ReadAllBytes(victim.DatabasePath));
    }

    // Exit 2: a nested repository at .tenet (a .git folder), or a submodule's checkout (a .git file), with a database.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RSec9_Sync_WithANestedRepositoryAtDotTenet_ExitsTwo(bool gitFolder)
    {
        Sync(repository);
        var nested = Path.Combine(repository.Root, ".tenet", ".git");
        if (gitFolder)
        {
            Directory.CreateDirectory(nested);
        }
        else
        {
            File.WriteAllText(nested, "gitdir: ../elsewhere\n");
        }

        var (exitCode, _, stderr) = Sync(repository);

        Assert.Equal(2, exitCode);
        Assert.Contains("submodule or nested repository", stderr, StringComparison.Ordinal);
    }

    // Exit 2: a gitlink at .tenet in the index (a submodule not checked out) is refused although nothing shows on disk.
    [Fact]
    public void RSec9_Sync_WithAGitlinkAtDotTenet_ExitsTwo()
    {
        var head = repository.Git("rev-parse", "HEAD").Trim();
        repository.Git("update-index", "--add", "--cacheinfo", $"160000,{head},.tenet");

        var (exitCode, _, stderr) = Sync(repository);

        Assert.Equal(2, exitCode);
        Assert.Contains("submodule or nested repository", stderr, StringComparison.Ordinal);
    }

    // Exit 2: not inside a repository that has .tenet/ (a usage or config error).
    [Fact]
    public void Sync_OutsideATenetRepository_ExitsTwo()
    {
        using var plain = CaptureRepository.Create(config: null);

        var (exitCode, stdout, stderr) = Sync(plain);

        Assert.Equal(2, exitCode);
        Assert.Equal("", stdout);
        Assert.StartsWith("tenet: no Tenet repository here", stderr, StringComparison.Ordinal);
    }

    // Exit 2 (SPEC.md §7.1, owner decision 2026-12-12, DECISIONS G3-a): a database that is a link is refused, and nothing
    // is written through it (a junction on Windows, a symbolic link elsewhere).
    [Fact]
    public void RSec9_Sync_WithALinkedDatabase_ExitsTwo()
    {
        var outside = Directory.CreateDirectory(Path.Combine(Directory.GetParent(repository.Root)!.FullName, "outside")).FullName;
        Init.TestLinks.Directory(repository.DatabasePath, outside);
        try
        {
            var (exitCode, stdout, stderr) = Sync(repository);

            Assert.Equal((2, ""), (exitCode, stdout));
            Assert.StartsWith("tenet: sync failed: ", stderr, StringComparison.Ordinal);
            Assert.Contains("is a link", stderr, StringComparison.Ordinal);
            Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
        }
        finally
        {
            // Removes the link itself, never its target, even when an assertion above failed.
            Directory.Delete(repository.DatabasePath);
        }
    }

    // Exit 2: a config error (FR-19: an llm section in the repo config).
    [Fact]
    public void Sync_WithAForbiddenRepoConfig_ExitsTwo()
    {
        using var broken = CaptureRepository.Create(config: "version: 1\nllm:\n  provider: openai\n");

        var (exitCode, _, stderr) = Sync(broken);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("tenet: sync failed: ", stderr, StringComparison.Ordinal);
    }

    // Exit 2: an option sync does not have is a usage error.
    [Fact]
    public void Sync_WithAnUnknownOption_ExitsTwo()
    {
        var (exitCode, _, stderr) = Sync(repository, "--no-such-option");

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
            result = await Task.Run(() => Sync(repository), Token);
        }

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("locked", result.Stderr, StringComparison.Ordinal);
    }

    // SPEC.md §7.1 (defence in depth, owner decision 2026-11-26): a link below the Claude Code projects folder could point
    // anywhere, so a stored transcript path through one is never opened.
    [Fact]
    public async Task RSec9_Sync_OpensNoTranscriptThroughALinkBelowTheProjectsFolder()
    {
        Sync(repository);
        var outside = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(repository.Root)!, "outside")).FullName;
        repository.WriteFixtureTranscript();
        File.Move(repository.TranscriptPath, Path.Combine(outside, Path.GetFileName(repository.TranscriptPath)));
        var linked = Path.Combine(repository.ClaudeFolder, "projects", "linked");
        Init.TestLinks.Directory(linked, outside);
        await repository.RegisterSessionAsync(Path.Combine(linked, Path.GetFileName(repository.TranscriptPath)));

        var (exitCode, stdout, _) = Sync(repository);

        Directory.Delete(linked);
        Assert.Equal(0, exitCode);
        Assert.Contains("0 session(s) with new transcript lines", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
    }

    // SPEC.md §7.18 (FR-23): `--history` also reads the repository's existing Claude Code transcripts (fixture Claude
    // folder, R-TEST-4), storing their AI edits as history, and the commits of the last learning.history_days days.
    [Fact]
    public async Task FR23_SyncHistory_ImportsTheTranscriptsAndTheCommitsOfTheHistoryWindow_ExitsZero()
    {
        using var dated = CaptureRepository.Create(config: "version: 1\nlearning:\n  history_days: 10\n", withCommit: false);
        dated.CommitAt("old.ts", "let old;\n", "old", DateTimeOffset.UtcNow.AddDays(-20));
        var recent = dated.CommitAt("a.ts", "let a;\n", "recent", DateTimeOffset.UtcNow.AddDays(-5));
        var head = dated.Commit("b.ts", "let b;\n", "head");
        dated.WriteHistoryTranscript(HistorySession);

        var (exitCode, stdout, stderr) = Sync(dated, "--history");

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Equal(
            "tenet: synced: 0 session(s) with new transcript lines, 1 new commit(s) recorded.\n"
            + "tenet: history: 1 transcript(s) imported, 1 commit(s) of the last 10 day(s) recorded.\n",
            stdout.ReplaceLineEndings("\n"));
        Assert.Equal(1L, await dated.ScalarAsync($"SELECT COUNT(*) FROM ai_edits WHERE session_id = '{HistorySession}' AND source = 'history';"));
        Assert.Equal(2L, await dated.ScalarAsync($"SELECT COUNT(*) FROM commits WHERE sha IN ('{recent}', '{head}');"));
        Assert.Equal(2L, await dated.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    // SPEC.md §7.18 (PLAN T2.9): a second run stores nothing new.
    [Fact]
    public async Task FR23_SyncHistoryAgain_StoresNothingNew()
    {
        repository.Commit("a.ts", "let a;\n", "second");
        repository.WriteHistoryTranscript(HistorySession);
        Sync(repository, "--history");
        var dump = await repository.DumpAsync();

        var (exitCode, stdout, _) = Sync(repository, "--history");

        Assert.Equal(0, exitCode);
        Assert.Contains("tenet: history: 0 transcript(s) imported, 0 commit(s) of the last 30 day(s) recorded.", stdout, StringComparison.Ordinal);
        Assert.Equal(dump, await repository.DumpAsync());
    }

    // R-SEC-9 (SPEC.md §7.18): a transcript file in a matching folder that is a symbolic link could point anywhere, so it is
    // not opened. Skipped where the machine does not allow a file symbolic link.
    [Fact]
    public async Task RSec9_SyncHistory_OpensNoTranscriptThatIsALink()
    {
        var outside = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(repository.Root)!, "outside")).FullName;
        repository.WriteHistoryTranscript(HistorySession);
        var transcript = repository.HistoryTranscriptPath(HistorySession);
        var target = Path.Combine(outside, Path.GetFileName(transcript));
        File.Move(transcript, target);
        Init.TestLinks.File(transcript, target);

        var (exitCode, stdout, _) = Sync(repository, "--history");

        File.Delete(transcript);
        Assert.Equal(0, exitCode);
        Assert.Contains("tenet: history: 0 transcript(s) imported", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    // R-SEC-9 (SPEC.md §7.18): a folder of the projects folder that is a link could point anywhere, so it is not listed.
    [Fact]
    public async Task RSec9_SyncHistory_OpensNoTranscriptThroughALinkedProjectsFolder()
    {
        var outside = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(repository.Root)!, "outside")).FullName;
        repository.WriteHistoryTranscript(HistorySession);
        var encoded = Path.GetDirectoryName(repository.HistoryTranscriptPath(HistorySession))!;
        foreach (var file in Directory.GetFiles(encoded))
        {
            File.Move(file, Path.Combine(outside, Path.GetFileName(file)));
        }

        Directory.Delete(encoded);
        Init.TestLinks.Directory(encoded, outside);

        var (exitCode, stdout, _) = Sync(repository, "--history");

        Directory.Delete(encoded);
        Assert.Equal(0, exitCode);
        Assert.Contains("tenet: history: 0 transcript(s) imported", stdout, StringComparison.Ordinal);
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    private static (int ExitCode, string Stdout, string Stderr) Sync(CaptureRepository repository, params string[] options)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        // The user config folders are never read by sync; they point at a folder that does not exist (R-TEST-4). The
        // Claude Code folder is the repository's fixture folder.
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), NoFolder, NoFolder, NoFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null));
        var exitCode = CompositionRoot.Run(["sync", .. options], environment);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
