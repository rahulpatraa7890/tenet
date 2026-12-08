using Tenet.Core.Git;

namespace Tenet.Core.Tests.Git;

// FR-19, SPEC.md §7.13: a submodule's own config is out of reach of the superproject's -c flags. git checks a dirty
// submodule by running git inside it (its clean filter runs), and with diff.submodule=diff it diffs inside the
// submodule (its diff.external runs, even with --no-ext-diff on the outer command). GitClient ignores submodules in
// diffs and shows them as short commit lines in log and show.
[Trait("Category", "Integration")]
public sealed class HostileSubmoduleTests : IAsyncLifetime
{
    private const string SubmoduleCleanFilter = "submodule-clean-filter";
    private const string SubmoduleExternalDiff = "submodule-external-diff";

    private TempGitRepository source = null!;
    private TempGitRepository repository = null!;
    private MarkerScripts scripts = null!;
    private GitClient client = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Operations => ["log", "show", "diff", "staged diff"];

    public static TheoryData<string[], string[]> UnsafeCommands => new()
    {
        { ["diff", "HEAD"], [SubmoduleCleanFilter, SubmoduleExternalDiff] },
        { ["diff", "--cached"], [SubmoduleExternalDiff] },
        { ["log", "-p"], [SubmoduleExternalDiff] },
        { ["show", "HEAD"], [SubmoduleExternalDiff] },
    };

    public async ValueTask InitializeAsync()
    {
        source = await TempGitRepository.CreateAsync();
        source.Write(".gitattributes", "*.txt filter=tenet-sub\n");
        source.Write("s.txt", "s\n");
        await source.CommitAllAsync("sub first");

        repository = await TempGitRepository.CreateAsync();
        scripts = new MarkerScripts(repository.Outside);
        repository.Write("x.txt", "x\n");
        await repository.CommitAllAsync("first");
        await repository.GitAsync("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", source.Root.Replace('\\', '/'), "sub");
        await repository.CommitAllAsync("add submodule");
        await CommitInSubmoduleAsync("s\ncommitted\n");
        await repository.CommitAllAsync("bump submodule");
        await CommitInSubmoduleAsync("s\ncommitted\nstaged\n");
        await repository.GitAsync("add", "sub");
        File.WriteAllText(Path.Combine(repository.Root, "sub", "s.txt"), "s\ncommitted\nstaged\ndirty\n");

        var submodule = Path.Combine(repository.Root, "sub");
        await repository.GitAsync("-C", submodule, "config", "filter.tenet-sub.clean", scripts.Create(SubmoduleCleanFilter));
        await repository.GitAsync("-C", submodule, "config", "diff.external", scripts.Create(SubmoduleExternalDiff));
        await repository.GitAsync("config", "diff.submodule", "diff");
        client = repository.Client();
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        source.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [MemberData(nameof(UnsafeCommands))]
    public async Task FR19_HostileSubmoduleIsLive_PlainGitRunsItsScripts(string[] command, string[] expectedMarkers)
    {
        Assert.Empty(scripts.Written());

        await repository.TryGitAsync(null, command);

        Assert.Equal(expectedMarkers.Order(StringComparer.Ordinal), scripts.Written());
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_HostileSubmodule_GitClientRunsNoneOfItsScripts(string operation)
    {
        var succeeded = operation switch
        {
            "log" => (await client.LogAsync("HEAD", 10, Token)).IsSuccess,
            "show" => (await client.ShowFileAsync("HEAD", "x.txt", 1 << 24, Token)).IsSuccess,
            "diff" => (await client.DiffAsync(1 << 24, Token)).IsSuccess,
            "staged diff" => (await client.StagedDiffAsync(1 << 24, Token)).IsSuccess,
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        Assert.True(succeeded, $"{operation} failed on the repository with a hostile submodule.");
        Assert.Empty(scripts.Written());
    }

    private async Task CommitInSubmoduleAsync(string content)
    {
        var submodule = Path.Combine(repository.Root, "sub");
        File.WriteAllText(Path.Combine(submodule, "s.txt"), content);
        await repository.GitAsync("-C", submodule, "commit", "--quiet", "-am", "sub change");
    }
}
