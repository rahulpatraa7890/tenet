namespace Tenet.Core.Tests.Git;

// Where git runs this repository's hooks, which `tenet init` needs to add its calls (SPEC.md §7.11).
[Trait("Category", "Integration")]
public sealed class GitHooksLocationTests : IAsyncLifetime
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
    public async Task HooksLocation_WithoutHooksPath_IsTheGitHooksFolder()
    {
        var result = await repository.Client().HooksLocationAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Null(result.Value.ConfiguredPath);
        Assert.Equal(Path.Combine(repository.Root, ".git", "hooks"), result.Value.Directory);
    }

    [Fact]
    public async Task HooksLocation_WithRelativeHooksPath_IsThatFolderInsideTheRepository()
    {
        await repository.GitAsync("config", "core.hooksPath", ".husky/_");

        var result = await repository.Client().HooksLocationAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(".husky/_", result.Value.ConfiguredPath);
        Assert.Equal(Path.Combine(repository.Root, ".husky", "_"), result.Value.Directory);
    }

    [Fact]
    public async Task HooksLocation_WithAbsoluteHooksPath_IsThatFolder()
    {
        var outside = Path.Combine(repository.Outside, "shared-hooks");
        await repository.GitAsync("config", "core.hooksPath", outside);

        var result = await repository.Client().HooksLocationAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(outside, result.Value.ConfiguredPath);
        Assert.Equal(Path.GetFullPath(outside), Path.GetFullPath(result.Value.Directory));
    }

    // uninstall cleans the git directory's own hooks folder too, and that is the fixed path of the git_* flags
    // (SPEC.md §7.15), whatever core.hooksPath says now.
    [Theory]
    [InlineData(null)]
    [InlineData("githooks")]
    [InlineData(".husky/_")]
    public async Task HooksLocation_GitDirectoryHooks_IsDotGitHooksWhateverTheHooksPath(string? hooksPath)
    {
        if (hooksPath is not null)
        {
            await repository.GitAsync("config", "core.hooksPath", hooksPath);
        }

        var result = await repository.Client().HooksLocationAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(Path.Combine(repository.Root, ".git", "hooks"), result.Value.GitDirectoryHooks);
    }

    [Fact]
    public async Task HooksLocation_RunsHardenedGitOnly()
    {
        var real = new Tenet.Core.Processes.SystemProcessRunner();
        var recording = new RecordingProcessRunner(request => real.RunAsync(request, Token).GetAwaiter().GetResult());
        var client = new Tenet.Core.Git.GitClient(recording, GitLocators.OnPath(), repository.Root);

        var result = await client.HooksLocationAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(3, recording.Requests.Count);
        Assert.All(recording.Requests, request =>
        {
            Assert.Contains("core.fsmonitor=false", request.Arguments);
            Assert.Contains("--no-lazy-fetch", request.Arguments);
            Assert.Contains("--work-tree=" + Path.GetFullPath(repository.Root), request.Arguments);
        });
    }
}
