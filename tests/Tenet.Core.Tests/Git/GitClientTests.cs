using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// GitClient against the real git on throw-away repositories (R-TEST-4).
[Trait("Category", "Integration")]
public sealed class GitClientTests : IAsyncLifetime
{
    private TempGitRepository repository = null!;
    private GitClient client = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        repository = await TempGitRepository.CreateAsync();
        client = repository.Client();
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Log_ReturnsCommitsNewestFirstWithMetadataAndFiles()
    {
        repository.Write("a.txt", "one\n");
        var first = await repository.CommitAllAsync("first line\n\nbody");
        repository.Write("a.txt", "two\n");
        repository.Write("dir/sp ace.txt", "x\n");
        repository.Write("naïve.txt", "y\n");
        var second = await repository.CommitAllAsync("second");

        var result = await client.LogAsync("HEAD", 10, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Collection(
            result.Value,
            commit =>
            {
                Assert.Equal(second, commit.Sha);
                Assert.Equal("second", commit.Message);
                Assert.Equal("Tenet Test", commit.Author);
                Assert.Equal(["a.txt", "dir/sp ace.txt", "naïve.txt"], commit.Files);
            },
            commit =>
            {
                Assert.Equal(first, commit.Sha);
                Assert.Equal("first line\n\nbody", commit.Message);
                Assert.Equal(["a.txt"], commit.Files);
            });
        Assert.All(result.Value, commit =>
        {
            Assert.Matches("^[0-9a-f]{40}$", commit.PatchId);
            Assert.Equal(TimeSpan.Zero, commit.Timestamp.Offset);
            Assert.True(DateTimeOffset.UtcNow - commit.Timestamp < TimeSpan.FromHours(1));
        });
        Assert.NotEqual(result.Value[0].PatchId, result.Value[1].PatchId);
    }

    [Fact]
    public async Task Log_PatchIdMatchesGitsOwnPatchIdStable()
    {
        repository.Write("a.txt", "one\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "one\ntwo\n");
        var sha = await repository.CommitAllAsync("second");
        var expected = await GitsOwnPatchIdAsync(sha);

        var result = await client.LogAsync("HEAD", 1, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(expected, Assert.Single(result.Value).PatchId);
    }

    // patch_id lets an amended or rebased commit be counted once (SPEC.md §7.1).
    [Fact]
    public async Task Log_TheSameChangeOnAnotherBase_HasTheSamePatchIdAndAnotherSha()
    {
        repository.Write("a.txt", "a\n");
        repository.Write("b.txt", "b\n");
        await repository.CommitAllAsync("base");
        await repository.GitAsync("checkout", "--quiet", "-b", "side");
        repository.Write("a.txt", "a changed\n");
        var original = await repository.CommitAllAsync("change a");
        await repository.GitAsync("checkout", "--quiet", "main");
        repository.Write("b.txt", "b changed\n");
        await repository.CommitAllAsync("change b");
        await repository.GitAsync("cherry-pick", original);

        var picked = await client.LogAsync("main", 1, Token);
        var side = await client.LogAsync("side", 1, Token);

        Assert.True(picked.IsSuccess && side.IsSuccess);
        Assert.NotEqual(side.Value[0].Sha, picked.Value[0].Sha);
        Assert.Equal(side.Value[0].PatchId, picked.Value[0].PatchId);
    }

    [Fact]
    public async Task Log_EmptyCommit_HasNoFilesAndNoPatchId()
    {
        repository.Write("a.txt", "a\n");
        await repository.CommitAllAsync("first");
        var empty = await repository.CommitAllAsync("empty");

        var result = await client.LogAsync("HEAD", 10, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(2, result.Value.Count);
        Assert.Equal(empty, result.Value[0].Sha);
        Assert.Empty(result.Value[0].Files);
        Assert.Null(result.Value[0].PatchId);
        Assert.NotNull(result.Value[1].PatchId);
    }

    // A merge has no diff of its own in git log -p, so it has no patch id (owner decision: commits.patch_id may be NULL).
    [Fact]
    public async Task Log_MergeCommit_HasNoPatchId()
    {
        repository.Write("a.txt", "a\n");
        repository.Write("b.txt", "b\n");
        await repository.CommitAllAsync("base");
        await repository.GitAsync("checkout", "--quiet", "-b", "side");
        repository.Write("a.txt", "a side\n");
        await repository.CommitAllAsync("side");
        await repository.GitAsync("checkout", "--quiet", "main");
        repository.Write("b.txt", "b main\n");
        await repository.CommitAllAsync("main");
        await repository.GitAsync("merge", "--quiet", "--no-ff", "--no-edit", "side");

        var result = await client.LogAsync("HEAD", 1, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.StartsWith("Merge branch", result.Value[0].Message, StringComparison.Ordinal);
        Assert.Null(result.Value[0].PatchId);
    }

    [Fact]
    public async Task Log_StopsAtMaxCount()
    {
        for (var i = 0; i < 3; i++)
        {
            repository.Write("a.txt", $"{i}\n");
            await repository.CommitAllAsync($"c{i}");
        }

        var result = await client.LogAsync("HEAD", 2, Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(["c2", "c1"], result.Value.Select(c => c.Message));
    }

    [Fact]
    public async Task Log_UnknownRevision_IsGitFailed()
    {
        repository.Write("a.txt", "a\n");
        await repository.CommitAllAsync("first");

        var result = await client.LogAsync("no-such-branch", 1, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
    }

    // A revision that looks like an option must not become one: --output would write a file.
    [Fact]
    public async Task RevisionThatLooksLikeAnOption_IsNotAnOption()
    {
        repository.Write("a.txt", "a\n");
        await repository.CommitAllAsync("first");
        var written = Path.Combine(repository.Outside, "written");
        var revision = "--output=" + written.Replace('\\', '/');

        var log = await client.LogAsync(revision, 1, Token);
        var show = await client.ShowFileAsync(revision, "a.txt", Token);

        Assert.False(log.IsSuccess);
        Assert.False(show.IsSuccess);
        Assert.False(File.Exists(written), "A revision was read as an option.");
    }

    [Fact]
    public async Task ShowFile_ReturnsTheFileAtTheRevision()
    {
        repository.Write("dir/a b.txt", "old\n");
        var first = await repository.CommitAllAsync("first");
        repository.Write("dir/a b.txt", "new\n");
        await repository.CommitAllAsync("second");

        var old = await client.ShowFileAsync(first, "dir/a b.txt", Token);
        var current = await client.ShowFileAsync("HEAD", "dir/a b.txt", Token);

        Assert.Equal("old\n", old.Value);
        Assert.Equal("new\n", current.Value);
    }

    [Fact]
    public async Task ShowFile_MissingPath_IsGitFailed()
    {
        repository.Write("a.txt", "a\n");
        await repository.CommitAllAsync("first");

        var result = await client.ShowFileAsync("HEAD", "missing.txt", Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
    }

    [Fact]
    public async Task Diff_ReturnsStagedAndUnstagedChangesAgainstHead()
    {
        repository.Write("a.txt", "1\n2\n3\n4\n");
        repository.Write("gone.txt", "x\n");
        repository.Write("sp ace.txt", "s\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "1\nTWO\n3\n4\n5\n6\n");
        await repository.GitAsync("add", "a.txt");
        repository.Write("sp ace.txt", "S\n");
        File.Delete(Path.Combine(repository.Root, "gone.txt"));

        var result = await client.DiffAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(
            [new DiffHunk("a.txt", 2, 1), new DiffHunk("a.txt", 5, 2), new DiffHunk("sp ace.txt", 1, 1)],
            result.Value);
    }

    [Fact]
    public async Task StagedDiff_ReturnsOnlyTheIndexAgainstHead()
    {
        repository.Write("a.txt", "1\n2\n");
        repository.Write("b.txt", "b\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "1\n2\n3\n");
        repository.Write("new.txt", "n\nn\n");
        await repository.GitAsync("add", "a.txt", "new.txt");
        repository.Write("b.txt", "unstaged\n");

        var result = await client.StagedDiffAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new DiffHunk("a.txt", 3, 1), new DiffHunk("new.txt", 1, 2)], result.Value);
    }

    // The pre-commit hook of a repository's first commit has no HEAD yet.
    [Fact]
    public async Task StagedDiff_BeforeTheFirstCommit_ComparesWithNothing()
    {
        repository.Write("a.txt", "1\n2\n");
        await repository.GitAsync("add", "a.txt");

        var result = await client.StagedDiffAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new DiffHunk("a.txt", 1, 2)], result.Value);
    }

    // N1: a repository's core.worktree must not point Tenet's diffs at another folder.
    [Fact]
    public async Task FR19_CoreWorktreeElsewhere_DiffStillReadsTheRepositoryRoot()
    {
        repository.Write("a.txt", "a\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "a\nmine\n");
        var elsewhere = Path.Combine(repository.Outside, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "a.txt"), "x\ny\nz\n");
        await repository.GitAsync("config", "core.worktree", elsewhere.Replace('\\', '/'));
        var plain = await repository.TryGitAsync(null, "diff", "--unified=0", "HEAD");
        Assert.Contains("+z", plain.StandardOutput, StringComparison.Ordinal);

        var result = await client.DiffAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new DiffHunk("a.txt", 2, 1)], result.Value);
    }

    // S2: --attr-source needs the empty tree of the repository's own object format.
    [Fact]
    public async Task Sha256Repository_EveryOperationWorks()
    {
        using var sha256 = await TempGitRepository.CreateAsync("--object-format=sha256");
        var client256 = sha256.Client();
        sha256.Write("a.txt", "a\n");
        await sha256.CommitAllAsync("first");
        sha256.Write("a.txt", "a\nb\n");
        var sha = await sha256.CommitAllAsync("second");
        sha256.Write("a.txt", "a\nb\nc\n");

        var log = await client256.LogAsync("HEAD", 10, Token);
        var show = await client256.ShowFileAsync("HEAD", "a.txt", Token);
        var diff = await client256.DiffAsync(Token);
        var staged = await client256.StagedDiffAsync(Token);

        Assert.True(log.IsSuccess, log.IsSuccess ? null : log.Error.Message);
        Assert.Equal(sha, log.Value[0].Sha);
        Assert.Equal(64, sha.Length);
        Assert.NotNull(log.Value[0].PatchId);
        Assert.Equal("a\nb\n", show.Value);
        Assert.Equal([new DiffHunk("a.txt", 3, 1)], diff.Value);
        Assert.True(staged.IsSuccess, staged.IsSuccess ? null : staged.Error.Message);
        Assert.Empty(staged.Value);
    }

    // S3: two changes that differ only in bytes that are not UTF-8 must get two patch ids, each equal to git's own.
    [Fact]
    public async Task Log_NonUtf8Content_PatchIdsAreGitsOwnAndDistinct()
    {
        repository.Write("f.txt", "old\n");
        await repository.CommitAllAsync("base");
        await repository.GitAsync("checkout", "--quiet", "-b", "e-acute");
        repository.WriteBytes("f.txt", [(byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'\n']);
        var first = await repository.CommitAllAsync("latin-1 e acute");
        await repository.GitAsync("checkout", "--quiet", "main");
        await repository.GitAsync("checkout", "--quiet", "-b", "e-grave");
        repository.WriteBytes("f.txt", [(byte)'c', (byte)'a', (byte)'f', 0xE8, (byte)'\n']);
        var second = await repository.CommitAllAsync("latin-1 e grave");

        var acute = await client.LogAsync("e-acute", 1, Token);
        var grave = await client.LogAsync("e-grave", 1, Token);

        Assert.Equal(await GitsOwnPatchIdAsync(first), acute.Value[0].PatchId);
        Assert.Equal(await GitsOwnPatchIdAsync(second), grave.Value[0].PatchId);
        Assert.NotEqual(acute.Value[0].PatchId, grave.Value[0].PatchId);
    }

    // S4: the repository's diff settings must not change patch ids.
    [Fact]
    public async Task Log_RepositoryDiffSettings_DoNotChangePatchIds()
    {
        repository.Write("a.txt", "1\n2\n3\n4\n5\n6\n7\n8\n9\n");
        repository.Write("b.txt", "b\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "1\n2\nthree\n4\n5\n6\n7\neight\n9\n");
        File.Move(Path.Combine(repository.Root, "b.txt"), Path.Combine(repository.Root, "c.txt"));
        var sha = await repository.CommitAllAsync("second");
        var before = await client.LogAsync("HEAD", 1, Token);

        await repository.GitAsync("config", "diff.context", "0");
        await repository.GitAsync("config", "diff.algorithm", "histogram");
        await repository.GitAsync("config", "diff.renames", "copies");
        await repository.GitAsync("config", "diff.noprefix", "true");
        var after = await client.LogAsync("HEAD", 1, Token);

        Assert.Equal(sha, after.Value[0].Sha);
        Assert.Equal(before.Value[0].PatchId, after.Value[0].PatchId);
    }

    // S5: i18n.logOutputEncoding must not change what Tenet reads.
    [Fact]
    public async Task Log_RepositoryLogOutputEncoding_IsIgnored()
    {
        repository.Write("a.txt", "a\n");
        await repository.CommitAllAsync("café");
        await repository.GitAsync("config", "i18n.logOutputEncoding", "ISO-8859-1");

        var result = await client.LogAsync("HEAD", 1, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal("café", result.Value[0].Message);
    }

    // git's own pipeline, on raw bytes: git log -p -1 <sha> | git patch-id --stable.
    private async Task<string> GitsOwnPatchIdAsync(string sha)
    {
        var patch = await repository.GitOutputAsync(null, "log", "-p", "-1", sha);
        var ids = await repository.GitOutputAsync(patch.StandardOutputBytes.ToArray(), "patch-id", "--stable");
        return ids.StandardOutput.Split(' ')[0];
    }

    // T1.13 (owner decision 2026-11-26): a repository with no commit has nothing to record; that is not a git failure.
    [Fact]
    public async Task HasHeadCommit_IsFalseBeforeTheFirstCommit_AndTrueAfter()
    {
        var before = await client.HasHeadCommitAsync(Token);
        repository.Write("a.txt", "one\n");
        await repository.CommitAllAsync("first");
        var after = await client.HasHeadCommitAsync(Token);

        Assert.Equal((true, false), (before.IsSuccess, before.Value));
        Assert.True(after.Value);
    }

    // SPEC.md §5.7, §6 IGitIndex (owner decisions 2026-11-26): a tenet.db that git tracks is refused, so tracking is read
    // from the index: staged and committed paths are listed, untracked ones are not.
    [Fact]
    public async Task IndexEntries_SeeStagedAndCommittedPaths_NotUntrackedOnes()
    {
        repository.Write(".tenet/tenet.db", "x");
        repository.Write(".tenet/tenet.db-wal", "x");
        var untracked = await EntriesAsync(".tenet/tenet.db-wal");

        await repository.GitAsync("add", "--", ".tenet/tenet.db-wal");
        var staged = await EntriesAsync(".tenet/tenet.db-wal", ".tenet/tenet.db");
        await repository.CommitAllAsync("plant");
        var committed = await EntriesAsync(".tenet/tenet.db", ".tenet/tenet.db-wal");

        Assert.Empty(untracked);
        Assert.Equal([new GitIndexEntry(".tenet/tenet.db-wal", false)], staged);
        Assert.Equal([new GitIndexEntry(".tenet/tenet.db", false), new GitIndexEntry(".tenet/tenet.db-wal", false)], committed);
    }

    // A path is literal: a glob or magic pathspec in it matches nothing else; letter case does not matter, and the entry
    // comes back spelled as git has it.
    [Fact]
    public async Task IndexEntries_MatchPathsLiterally_InAnyCase_AsGitSpellsThem()
    {
        repository.Write(".Tenet/TENET.db", "x");
        await repository.CommitAllAsync("plant");

        var glob = await EntriesAsync(".tenet/tenet.d*");
        var magic = await EntriesAsync(":(glob).tenet/*");
        var otherCase = await EntriesAsync(".tenet/tenet.db");

        Assert.Empty(glob);
        Assert.Empty(magic);
        Assert.Equal([new GitIndexEntry(".Tenet/TENET.db", false)], otherCase);
    }

    // SPEC.md §5.7 (T1.13 security review): git lists no file inside a submodule, so a gitlink (mode 160000) is marked.
    [Fact]
    public async Task IndexEntries_MarkASubmoduleEntry_AsAGitlink()
    {
        repository.Write(".tenet/config.yml", "version: 1\n");
        var head = await repository.CommitAllAsync("seed");
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},.tenet/rules/vendor");
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},TENET~1");

        var entries = await EntriesAsync(".tenet", "tenet~1");

        Assert.Equal(
            [new GitIndexEntry(".tenet/config.yml", false), new GitIndexEntry(".tenet/rules/vendor", true), new GitIndexEntry("TENET~1", true)],
            entries.OrderBy(entry => entry.Path, StringComparer.Ordinal));
    }

    // One hardened ls-files call answers every path of the question (SPEC.md §6: fewer git processes per hook).
    [Fact]
    public async Task IndexEntries_RunOneHardenedLsFilesWithStages_AndALiteralPathspecPerPath()
    {
        var real = new SystemProcessRunner();
        var recording = new RecordingProcessRunner(request => real.RunAsync(request, Token).GetAwaiter().GetResult());
        IGitIndex hardened = new GitClient(recording, repository.Root);

        var result = await hardened.EntriesAsync([".tenet", "TENET~1/tenet.db"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(2, recording.Requests.Count);
        Assert.All(recording.Requests, request => Assert.Contains("core.attributesFile=/dev/null", request.Arguments));
        Assert.Equal(
            ["ls-files", "-z", "--stage", "--", ":(literal,icase).tenet", ":(literal,icase)TENET~1/tenet.db"],
            recording.Requests[1].Arguments.SkipWhile(argument => argument != "ls-files"));
    }

    private async Task<IReadOnlyList<GitIndexEntry>> EntriesAsync(params string[] paths)
    {
        var result = await client.EntriesAsync(paths, Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }
}
