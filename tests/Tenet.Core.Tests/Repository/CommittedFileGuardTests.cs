using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Tests.Git;

namespace Tenet.Core.Tests.Repository;

// SPEC.md §5.7 (owner decisions 2026-11-26): a repository is untrusted, so it could commit Tenet's own files, such as
// .tenet/tenet.db. A file in .tenet/ is refused when git tracks it, and every file is refused when .tenet is a submodule
// or nested repository, because git does not list the files inside one (T1.13 security review). Hostile fixtures with
// real git (R-TEST-11).
[Trait("Category", "Integration")]
public sealed class CommittedFileGuardTests : IAsyncLifetime
{
    private static readonly IReadOnlyList<string> Database = TenetFolder.DatabaseFiles;

    private TempGitRepository repository = null!;
    private RecordingProcessRunner git = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        repository = await TempGitRepository.CreateAsync();
        repository.Write(".tenet/config.yml", "version: 1\n");
        await repository.CommitAllAsync("set up Tenet");
        var real = new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60));
        git = new RecordingProcessRunner(request => real.RunAsync(request, Token).GetAwaiter().GetResult());
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task RSec9_AnUntrackedDatabase_InAPlainTenetFolder_IsAccepted()
    {
        repository.Write(".tenet/tenet.db", "x");

        var checkedFiles = await CheckAsync();

        Assert.True(checkedFiles.IsSuccess, checkedFiles.IsSuccess ? null : checkedFiles.Error.Message);
    }

    [Fact]
    public async Task RSec9_ATrackedDatabaseFile_IsRefused_NamingIt()
    {
        repository.Write(".tenet/tenet.db-wal", "x");
        await repository.CommitAllAsync("plant a journal");

        var checkedFiles = await CheckAsync();

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains(".tenet/tenet.db-wal is tracked by git", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    // A real submodule at .tenet whose own commit holds a tenet.db: the outer repository's index lists no such file.
    [Fact]
    public async Task RSec9_ASubmoduleAtDotTenet_WithACommittedDatabase_IsRefused()
    {
        using var planted = await TempGitRepository.CreateAsync();
        planted.Write("config.yml", "version: 1\n");
        planted.Write("tenet.db", "planted");
        await planted.CommitAllAsync("planted database");
        using var victim = await TempGitRepository.CreateAsync();
        victim.Write("README.md", "# demo\n");
        await victim.CommitAllAsync("first");
        await victim.GitAsync("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", planted.Root.Replace('\\', '/'), ".tenet");
        await victim.CommitAllAsync("add a submodule at .tenet");
        Assert.True(File.Exists(Path.Combine(victim.Root, ".tenet", "tenet.db")), "the fixture must check out the planted database");

        var checkedFiles = await new CommittedFileGuard(new Tenet.Core.Git.GitClient(git, victim.Root), victim.Root)
            .CheckAsync(Database, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains("submodule or nested repository", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    // A submodule that is not checked out has no .tenet/.git; the gitlink in the index still marks it.
    [Fact]
    public async Task RSec9_AGitlinkAtDotTenet_WithoutACheckout_IsRefused()
    {
        var head = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        await repository.GitAsync("rm", "--quiet", "--cached", "-r", "--", ".tenet");
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},.tenet");

        var checkedFiles = await CheckAsync();

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains("submodule or nested repository", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    // A nested repository (.tenet/.git a folder) or a submodule's checkout (.tenet/.git a file) is seen without git.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RSec9_ANestedRepositoryAtDotTenet_IsRefused_BeforeAnyGitProcess(bool gitFolder)
    {
        repository.Write(".tenet/tenet.db", "planted");
        if (gitFolder)
        {
            Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", ".git"));
        }
        else
        {
            repository.Write(".tenet/.git", "gitdir: ../elsewhere\n");
        }

        var checkedFiles = await CheckAsync();

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains("submodule or nested repository", checkedFiles.Error.Message, StringComparison.Ordinal);
        Assert.Empty(git.Requests);
    }

    // Only a file on disk can be opened, so only those are asked about; the submodule question is always asked.
    [Fact]
    public async Task RSec9_FilesNotOnDisk_AreNotAskedAbout()
    {
        var checkedFiles = await CheckAsync();

        Assert.True(checkedFiles.IsSuccess, checkedFiles.IsSuccess ? null : checkedFiles.Error.Message);
        Assert.DoesNotContain(git.Requests, request => request.Arguments.Contains("--cached"));
        Assert.Contains(git.Requests, request => request.Arguments.Contains("--stage"));
    }

    [Fact]
    public async Task AGitFailure_IsItsError()
    {
        var notARepository = Directory.CreateDirectory(Path.Combine(repository.Outside, "plain")).FullName;
        Directory.CreateDirectory(Path.Combine(notARepository, ".tenet"));

        var checkedFiles = await new CommittedFileGuard(new Tenet.Core.Git.GitClient(git, notARepository), notARepository)
            .CheckAsync(Database, Token);

        Assert.Equal(ErrorCode.GitFailed, checkedFiles.Error.Code);
    }

    private Task<Result> CheckAsync() =>
        new CommittedFileGuard(new Tenet.Core.Git.GitClient(git, repository.Root), repository.Root).CheckAsync(Database, Token);
}
