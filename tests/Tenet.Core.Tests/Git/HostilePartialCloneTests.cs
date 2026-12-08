using Tenet.Core.Git;

namespace Tenet.Core.Tests.Git;

// FR-19, R-SEC-14, SPEC.md §7.13: a partial clone fetches missing blobs from its promisor remote on demand. With an
// ssh remote and core.sshCommand set by the repository, that fetch runs the repository's command and opens the
// network. GitClient passes --no-lazy-fetch, so a missing blob is an error, never a fetch. The clone is made with
// file:// and --filter=blob:none (works on every OS), then its remote is pointed at ssh with a marker script as
// core.sshCommand; --no-checkout leaves every blob missing.
[Trait("Category", "Integration")]
public sealed class HostilePartialCloneTests : IAsyncLifetime
{
    private const string SshCommand = "ssh-command";

    private TempGitRepository origin = null!;
    private TempGitRepository repository = null!;
    private MarkerScripts scripts = null!;
    private GitClient client = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Operations => ["log", "show", "diff", "staged diff"];

    public static TheoryData<string[]> UnsafeCommands => new()
    {
        { ["show", "HEAD:a.txt"] },
        { ["log", "-p"] },
        { ["diff", "HEAD"] },
        { ["diff", "--cached"] },
    };

    public async ValueTask InitializeAsync()
    {
        origin = await TempGitRepository.CreateAsync();
        origin.Write("a.txt", "a\n");
        await origin.CommitAllAsync("first");
        origin.Write("a.txt", "a\nb\n");
        await origin.CommitAllAsync("second");
        await origin.GitAsync("config", "uploadpack.allowFilter", "true");

        repository = TempGitRepository.Empty();
        scripts = new MarkerScripts(repository.Outside);
        var url = "file://" + (origin.Root.StartsWith('/') ? string.Empty : "/") + origin.Root.Replace('\\', '/');
        await repository.GitAsync("clone", "--quiet", "--no-checkout", "--filter=blob:none", url, repository.Root);
        await repository.GitAsync("remote", "set-url", "origin", "ssh://tenet-test.invalid/repository");
        await repository.GitAsync("config", "core.sshCommand", scripts.Create(SshCommand));
        client = repository.Client();
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        origin.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [MemberData(nameof(UnsafeCommands))]
    public async Task FR19_HostilePartialCloneIsLive_PlainGitRunsTheSshCommand(string[] command)
    {
        Assert.Empty(scripts.Written());

        await repository.TryGitAsync(null, command);

        Assert.Equal([SshCommand], scripts.Written());
    }

    // The blobs are missing, so the calls that need them fail; what matters is that nothing was fetched.
    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_HostilePartialClone_GitClientNeverFetches(string operation)
    {
        _ = operation switch
        {
            "log" => (await client.LogAsync("HEAD", 10, Token)).IsSuccess,
            "show" => (await client.ShowFileAsync("HEAD", "a.txt", 1 << 24, Token)).IsSuccess,
            "diff" => (await client.DiffAsync(1 << 24, Token)).IsSuccess,
            "staged diff" => (await client.StagedDiffAsync(1 << 24, Token)).IsSuccess,
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        Assert.Empty(scripts.Written());
    }
}
