namespace Tenet.Core.Tests.Git;

// `tenet uninstall` trusts .tenet/installed.yml only when git does not track it, because a repository could commit one
// with every flag set (SPEC.md §7.11, §7.15; T1.15 security review). The question goes through the hardened GitClient.
[Trait("Category", "Integration")]
public sealed class GitTrackedFileTests : IAsyncLifetime
{
    private TempGitRepository repository = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => repository = await TempGitRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task IsTracked_UntrackedFile_IsFalse()
    {
        repository.Write(".tenet/installed.yml", "version: 1\n");

        var result = await repository.Client().IsTrackedAsync(".tenet/installed.yml", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.False(result.Value);
    }

    [Fact]
    public async Task IsTracked_CommittedFile_IsTrue()
    {
        repository.Write(".tenet/installed.yml", "version: 1\n");
        await repository.CommitAllAsync("hostile record");

        var result = await repository.Client().IsTrackedAsync(".tenet/installed.yml", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.True(result.Value);
    }

    [Fact]
    public async Task IsTracked_StagedFile_IsTrue()
    {
        repository.Write(".tenet/installed.yml", "version: 1\n");
        await repository.GitAsync("add", ".tenet/installed.yml");

        var result = await repository.Client().IsTrackedAsync(".tenet/installed.yml", Token);

        Assert.True(result.Value);
    }

    // On a case-insensitive file system `.Tenet/INSTALLED.yml` is the same file Tenet reads, so any spelling counts.
    [Fact]
    public async Task IsTracked_FileCommittedInAnotherCase_IsTrue()
    {
        await repository.GitAsync("config", "core.ignorecase", "false");
        repository.Write(".Tenet/INSTALLED.yml", "version: 1\n");
        await repository.CommitAllAsync("hostile record in another case");

        var result = await repository.Client().IsTrackedAsync(".tenet/installed.yml", Token);

        Assert.True(result.Value);
    }

    // The path is matched literally: a glob character in it does not match other files.
    [Fact]
    public async Task IsTracked_PathIsMatchedLiterally()
    {
        repository.Write("a.yml", "x\n");
        await repository.CommitAllAsync("one file");

        var result = await repository.Client().IsTrackedAsync("*.yml", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.False(result.Value);
    }

    [Fact]
    public async Task IsTracked_RunsHardenedGitOnly()
    {
        var real = new Tenet.Core.Processes.SystemProcessRunner();
        var recording = new RecordingProcessRunner(request => real.RunAsync(request, Token).GetAwaiter().GetResult());
        var client = new Tenet.Core.Git.GitClient(recording, repository.Root);

        var result = await client.IsTrackedAsync(".tenet/installed.yml", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(2, recording.Requests.Count);
        Assert.All(recording.Requests, request =>
        {
            Assert.Contains("core.fsmonitor=false", request.Arguments);
            Assert.Contains("--no-lazy-fetch", request.Arguments);
            Assert.Contains("--work-tree=" + Path.GetFullPath(repository.Root), request.Arguments);
        });
        Assert.Equal(["ls-files", "-z", "--cached", "--", ":(literal,icase).tenet/installed.yml"], recording.Requests[1].Arguments.SkipWhile(argument => argument != "ls-files"));
    }

    // A submodule (gitlink) at .tenet: the record inside it is not tracked by this repository, yet comes from elsewhere.
    [Fact]
    public async Task IsGitlink_SubmoduleEntryInTheIndex_IsTrue()
    {
        repository.Write("seed.txt", "x\n");
        var head = await repository.CommitAllAsync("seed");
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},.Tenet");

        var result = await repository.Client().IsGitlinkAsync(".tenet", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.True(result.Value);
    }

    [Fact]
    public async Task IsGitlink_PlainFolderWithTrackedFiles_IsFalse()
    {
        repository.Write(".tenet/config.yml", "version: 1\n");
        await repository.CommitAllAsync("config");

        var result = await repository.Client().IsGitlinkAsync(".tenet", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.False(result.Value);
    }

    [Fact]
    public async Task IsGitlink_RunsHardenedLsFilesWithStages()
    {
        var real = new Tenet.Core.Processes.SystemProcessRunner();
        var recording = new RecordingProcessRunner(request => real.RunAsync(request, Token).GetAwaiter().GetResult());
        var client = new Tenet.Core.Git.GitClient(recording, repository.Root);

        var result = await client.IsGitlinkAsync(".tenet", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.All(recording.Requests, request => Assert.Contains("core.attributesFile=/dev/null", request.Arguments));
        Assert.Equal(["ls-files", "-z", "--stage", "--", ":(literal,icase).tenet"], recording.Requests[1].Arguments.SkipWhile(argument => argument != "ls-files"));
    }

    [Fact]
    public async Task IsTracked_OutsideARepository_IsAFailure()
    {
        var folder = Directory.CreateDirectory(Path.Combine(repository.Outside, "not-a-repo")).FullName;
        var client = new Tenet.Core.Git.GitClient(
            new Tenet.Core.Processes.TimeoutProcessRunner(new Tenet.Core.Processes.SystemProcessRunner(), TimeSpan.FromSeconds(60)),
            folder);

        var result = await client.IsTrackedAsync(".tenet/installed.yml", Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(Tenet.Core.Results.ErrorCode.GitFailed, result.Error.Code);
    }
}
