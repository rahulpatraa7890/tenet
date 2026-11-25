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
        client = new GitClient(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), repository.Root);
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
        var patch = await repository.GitAsync("show", "--format=medium", sha);
        var expected = await PatchIdOfAsync(patch);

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

    private static async Task<string> PatchIdOfAsync(string patch)
    {
        var result = await new SystemProcessRunner().RunAsync(
            new ProcessRequest("git", ["patch-id", "--stable"], patch), Token);
        return result.Value.StandardOutput.Split(' ')[0];
    }
}
