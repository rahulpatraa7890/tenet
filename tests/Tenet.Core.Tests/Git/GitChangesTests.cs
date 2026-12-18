using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// The git questions of `tenet check` (SPEC.md §7.8 Details of `tenet check`; DECISIONS W4-d T4.5 (1), (3), (8), W4-f
// T4.5-1) against the real git on throw-away repositories (R-TEST-4).
[Trait("Category", "Integration")]
public sealed class GitChangesTests : IAsyncLifetime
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

    // --staged: a file with an unstaged change is checked from the index (W4-d T4.5 (8)).
    [Fact]
    public async Task UnstagedDiff_ReturnsOnlyTheWorkingTreeAgainstTheIndex()
    {
        repository.Write("a.txt", "1\n2\n");
        repository.Write("b.txt", "b\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "1\n2\n3\n");
        await repository.GitAsync("add", "a.txt");
        repository.Write("b.txt", "B\nB\n");

        var result = await client.UnstagedDiffAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new DiffHunk("b.txt", 1, 2)], result.Value);
    }

    // --ci: HEAD^1..HEAD (W4-d T4.5 (1)).
    [Fact]
    public async Task CommitDiff_AgainstTheParent_ReturnsTheCommitsChanges()
    {
        repository.Write("a.txt", "1\n2\n");
        repository.Write("gone.txt", "g\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "1\nTWO\n");
        repository.Write("new.txt", "n\n");
        File.Delete(Path.Combine(repository.Root, "gone.txt"));
        await repository.CommitAllAsync("second");
        repository.Write("a.txt", "not committed\n");

        var result = await client.CommitDiffAsync("HEAD^1", "HEAD", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new DiffHunk("a.txt", 2, 1), new DiffHunk("new.txt", 1, 1)], result.Value);
    }

    // A real root commit is wholly changed (W4-f T4.5-1): it is diffed against the empty tree.
    [Fact]
    public async Task CommitDiff_WithNoParent_ComparesWithTheEmptyTree()
    {
        repository.Write("a.txt", "1\n2\n");
        await repository.CommitAllAsync("root");

        var result = await client.CommitDiffAsync(null, "HEAD", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new DiffHunk("a.txt", 1, 2)], result.Value);
    }

    [Fact]
    public async Task CommitExists_IsTrueForAParent_AndFalseForARootsParent()
    {
        repository.Write("a.txt", "1\n");
        await repository.CommitAllAsync("root");

        var root = await client.CommitExistsAsync("HEAD^1", Token);
        await repository.CommitAllAsync("second");
        var second = await client.CommitExistsAsync("HEAD^1", Token);

        Assert.True(root.IsSuccess && second.IsSuccess);
        Assert.False(root.Value);
        Assert.True(second.Value);
    }

    // A revision that looks like an option is never read as one (it comes after --end-of-options).
    [Fact]
    public async Task CommitExists_ARevisionThatLooksLikeAnOption_IsNotAnOption()
    {
        repository.Write("a.txt", "1\n");
        await repository.CommitAllAsync("root");

        var result = await client.CommitExistsAsync("--output=x", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.False(result.Value);
        Assert.False(File.Exists(Path.Combine(repository.Root, "x")));
    }

    [Fact]
    public async Task IsShallow_IsFalseForAFullRepository_AndTrueForADepthOneClone()
    {
        repository.Write("a.txt", "1\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "2\n");
        await repository.CommitAllAsync("second");
        using var clone = TempGitRepository.Empty();
        await clone.GitAsync("clone", "--quiet", "--depth=1", "--no-local", "file://" + repository.Root.Replace('\\', '/'), clone.Root);

        var full = await client.IsShallowAsync(Token);
        var shallow = await clone.Client().IsShallowAsync(Token);

        Assert.True(full.IsSuccess, full.IsSuccess ? null : full.Error.Message);
        Assert.True(shallow.IsSuccess, shallow.IsSuccess ? null : shallow.Error.Message);
        Assert.False(full.Value);
        Assert.True(shallow.Value);
    }

    [Fact]
    public async Task ShowStagedFile_ReturnsTheIndexVersion_NotTheWorkingTree()
    {
        repository.Write("a.txt", "committed\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "staged\n");
        await repository.GitAsync("add", "a.txt");
        repository.Write("a.txt", "working\n");

        var result = await client.ShowStagedFileAsync("a.txt", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal("staged\n", result.Value);
    }

    // `:<path>` reads the stage-0 entry of exactly that path: a name holding a colon is not a stage number.
    [Fact]
    public async Task ShowStagedFile_APathWithAColon_IsReadAsThatPath()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A file name with a colon cannot be created on Windows.");

        repository.Write("0:a.txt", "colon\n");
        repository.Write("a.txt", "plain\n");
        await repository.GitAsync("add", "--all");

        var result = await client.ShowStagedFileAsync("0:a.txt", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal("colon\n", result.Value);
    }

    [Fact]
    public async Task ShowStagedFile_APathNotInTheIndex_IsGitFailed()
    {
        repository.Write("a.txt", "1\n");
        await repository.CommitAllAsync("first");

        var result = await client.ShowStagedFileAsync("missing.txt", Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
    }

    // --changed and --all add untracked, non-ignored files (W4-d T4.5 (3)).
    [Fact]
    public async Task Untracked_ListsNewFiles_NotIgnoredOrTrackedOnes()
    {
        repository.Write(".gitignore", "build/\n");
        repository.Write("tracked.txt", "t\n");
        await repository.CommitAllAsync("first");
        repository.Write("new.txt", "n\n");
        repository.Write("src/deep/new two.ts", "x\n");
        repository.Write("build/out.js", "o\n");

        var result = await repository.Index().UntrackedAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(["new.txt", "src/deep/new two.ts"], result.Value.Order(StringComparer.Ordinal));
    }

    // A nested repository is listed by git as a folder (`nested/`); it is not a file to check.
    [Fact]
    public async Task Untracked_LeavesOutANestedRepository()
    {
        repository.Write("tracked.txt", "t\n");
        await repository.CommitAllAsync("first");
        Directory.CreateDirectory(Path.Combine(repository.Root, "nested"));
        await repository.GitAsync("-C", Path.Combine(repository.Root, "nested"), "init", "--quiet");
        repository.Write("nested/inner.txt", "i\n");

        var result = await repository.Index().UntrackedAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Empty(result.Value);
    }
}
