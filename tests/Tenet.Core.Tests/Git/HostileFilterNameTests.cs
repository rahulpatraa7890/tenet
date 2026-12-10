using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// FR-19, SPEC.md §7.13: filter drivers that GitClient cannot or must not run.
[Trait("Category", "Integration")]
public sealed class HostileFilterNameTests : IAsyncLifetime
{
    private const string NotUtf8Filter = "not-utf8-filter";
    private const string RequiredFilter = "required-filter";
    private const string EmptyNameFilter = "empty-name-filter";

    private TempGitRepository repository = null!;
    private MarkerScripts scripts = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        repository = await TempGitRepository.CreateAsync();
        scripts = new MarkerScripts(repository.Outside);
        repository.Write("a.txt", "a\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "a\nchanged\n");
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR19_FilterNameNotUtf8_FixtureIsLive_PlainGitRunsIt()
    {
        await ConfigureNotUtf8FilterAsync();

        await repository.TryGitAsync(null, "diff", "HEAD");

        Assert.Equal([NotUtf8Filter], scripts.Written());
    }

    // The name 0xE9 "vil" cannot be passed back to git in argv, so it cannot be blanked: the call is refused.
    [Fact]
    public async Task FR19_FilterNameNotUtf8_DiffIsRefusedAndTheFilterNeverRuns()
    {
        await ConfigureNotUtf8FilterAsync();

        var result = await repository.Client().DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Empty(scripts.Written());
    }

    [Fact]
    public async Task FR19_EmptyFilterName_FixtureIsLive_PlainGitRunsIt()
    {
        await ConfigureEmptyNameFilterAsync();

        await repository.TryGitAsync(null, "diff", "HEAD");

        Assert.Equal([EmptyNameFilter], scripts.Written());
    }

    // [filter ""] with "filter=" in the attributes: an empty name cannot be blanked, so the call is refused.
    [Fact]
    public async Task FR19_EmptyFilterName_DiffIsRefusedAndTheFilterNeverRuns()
    {
        await ConfigureEmptyNameFilterAsync();

        var result = await repository.Client().DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Empty(scripts.Written());
    }

    [Fact]
    public async Task FR19_RequiredFilter_FixtureIsLive_PlainGitRunsIt()
    {
        await ConfigureRequiredFilterAsync();

        await repository.TryGitAsync(null, "diff", "HEAD");

        Assert.Equal([RequiredFilter], scripts.Written());
    }

    // Blanked but required: git refuses the diff, which is expected (SPEC.md §7.13); the filter never runs.
    [Fact]
    public async Task FR19_RequiredFilter_DiffFailsAndTheFilterNeverRuns()
    {
        await ConfigureRequiredFilterAsync();

        var result = await repository.Client().DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Empty(scripts.Written());
    }

    // Written as bytes: the driver name is not valid UTF-8, so it cannot go through git config's argv either.
    private async Task ConfigureNotUtf8FilterAsync()
    {
        var gitFolder = Path.Combine(repository.Root, ".git");
        byte[] name = [0xE9, .. "vil"u8];
        byte[] section = [.. "[filter \""u8, .. name, .. "\"]\n\tclean = "u8, .. System.Text.Encoding.UTF8.GetBytes(scripts.Create(NotUtf8Filter)), (byte)'\n'];
        await using (var config = new FileStream(Path.Combine(gitFolder, "config"), FileMode.Append))
        {
            await config.WriteAsync(section, Token);
        }

        await File.WriteAllBytesAsync(
            Path.Combine(gitFolder, "info", "attributes"), [.. "*.txt filter="u8, .. name, (byte)'\n'], Token);
    }

    private async Task ConfigureEmptyNameFilterAsync()
    {
        var gitFolder = Path.Combine(repository.Root, ".git");
        await File.AppendAllTextAsync(
            Path.Combine(gitFolder, "config"), $"[filter \"\"]\n\tclean = {scripts.Create(EmptyNameFilter)}\n", Token);
        await File.WriteAllTextAsync(Path.Combine(gitFolder, "info", "attributes"), "*.txt filter=\n", Token);
    }

    private async Task ConfigureRequiredFilterAsync()
    {
        await File.WriteAllTextAsync(
            Path.Combine(repository.Root, ".git", "info", "attributes"), "*.txt filter=tenet-required\n", Token);
        await repository.GitAsync("config", "filter.tenet-required.clean", scripts.Create(RequiredFilter));
        await repository.GitAsync("config", "filter.tenet-required.required", "true");
    }
}
