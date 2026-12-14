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
    private static readonly IShortNames NoShortNames = new FakeShortNames([]);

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

    // SPEC.md §5.7 (owner decision 2026-11-26): a short name that cannot be read for an existing .tenet or database file
    // is not "no short name"; the database is refused and git is not asked.
    [Theory]
    [InlineData(".tenet")]
    [InlineData(".tenet/tenet.db")]
    public async Task RSec9_AShortNameThatCannotBeRead_FailsClosed(string unreadable)
    {
        repository.Write(".tenet/tenet.db", "x");
        var failing = new FailingShortNames(Path.GetFullPath(Path.Combine(repository.Root, unreadable)));

        var checkedFiles = await CheckAsync(failing);

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains("no short name for", checkedFiles.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(git.Requests, request => request.Arguments.Contains("ls-files"));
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

        var checkedFiles = await new CommittedFileGuard(new Tenet.Core.Git.GitIndex(git, GitLocators.OnPath(), victim.Root), NoShortNames, victim.Root)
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
        Assert.DoesNotContain(git.Requests, request => request.Arguments.Contains(":(literal,icase).tenet/tenet.db"));
        Assert.Contains(git.Requests, request => request.Arguments.Contains(":(literal,icase).tenet"));
    }

    // SPEC.md §5.7 (owner decision 2026-11-26, T1.13 re-review): on Windows git can write a committed TENET~1/tenet.db
    // through the 8.3 short name of .tenet, so the index holds no .tenet/tenet.db. Every spelling is asked about.
    [Theory]
    [InlineData("TENET~1/tenet.db", true, false)]
    [InlineData(".tenet/TENETD~1.DB-", false, true)]
    [InlineData("tenet~1/TENETD~1.DB-", true, true)]
    public async Task RSec9_ADatabaseCommittedUnderAnyShortNameSpelling_IsRefused(string committedAs, bool shortFolder, bool shortFile)
    {
        repository.Write(".tenet/tenet.db", "planted");
        repository.Write(".tenet/tenet.db-wal", "planted");
        await PlantAsync(committedAs);
        var names = new Dictionary<string, string>();
        if (shortFolder)
        {
            names[Path.GetFullPath(Path.Combine(repository.Root, ".tenet"))] = "TENET~1";
        }

        if (shortFile)
        {
            names[Path.GetFullPath(Path.Combine(repository.Root, ".tenet", "tenet.db-wal"))] = "TENETD~1.DB-";
        }

        var checkedFiles = await CheckAsync(new FakeShortNames(names));

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains($"{committedAs} is tracked by git", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RSec9_AGitlinkAtTheShortNameOfDotTenet_IsRefused()
    {
        var head = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},TENET~1");
        var names = new Dictionary<string, string> { [Path.GetFullPath(Path.Combine(repository.Root, ".tenet"))] = "TENET~1" };

        var checkedFiles = await CheckAsync(new FakeShortNames(names));

        Assert.Contains("submodule or nested repository", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    // Every spelling goes to git in one ls-files call (SPEC.md §6 IGitIndex): the config query and that call, no more.
    [Fact]
    public async Task RSec9_AllSpellings_AreAskedInOneGitCall()
    {
        foreach (var file in Database)
        {
            repository.Write(file, "x");
        }

        var checkedFiles = await CheckAsync(new FakeShortNames(new() { [Path.GetFullPath(Path.Combine(repository.Root, ".tenet"))] = "TENET~1" }));

        Assert.True(checkedFiles.IsSuccess, checkedFiles.IsSuccess ? null : checkedFiles.Error.Message);
        var lsFiles = Assert.Single(git.Requests, request => request.Arguments.Contains("ls-files"));
        Assert.Contains(":(literal,icase)TENET~1/tenet.db-shm", lsFiles.Arguments);
        Assert.Equal(2, git.Requests.Count);
    }

    // The attack itself, on a real NTFS volume with 8.3 names on (reproduced with git 2.54.0.windows.1): a clone writes
    // the committed TENET~1/tenet.db into .tenet/tenet.db. Skipped where the test volume has no 8.3 names.
    [Fact]
    public async Task RSec9_ARealCloneWritingTheDatabaseThroughTheShortName_IsRefused()
    {
        var shortNames = new Win32ShortNames();
        Assert.SkipUnless(ShortNameProbe.VolumeGivesShortNames(repository.Outside), "This volume gives no 8.3 short names (or this is not Windows).");
        await PlantAsync("TENET~1/tenet.db");
        await repository.GitAsync("commit", "--quiet", "-m", "plant a database through the short name");
        using var clone = TempGitRepository.Empty();
        await clone.GitAsync("clone", "--quiet", repository.Root.Replace('\\', '/'), ".");
        Assert.True(File.Exists(Path.Combine(clone.Root, ".tenet", "tenet.db")), "git must write the database through the alias");
        Assert.Equal("", await clone.GitAsync("ls-files", "--", ".tenet/tenet.db"));

        var checkedFiles = await new CommittedFileGuard(new Tenet.Core.Git.GitIndex(git, GitLocators.OnPath(), clone.Root), shortNames, clone.Root)
            .CheckAsync(Database, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains("TENET~1/tenet.db is tracked by git", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    // `tenet uninstall --purge` keeps each tracked file and deletes the rest (SPEC.md §7.15), so it needs every tracked
    // file with the name git has for it (for `git rm --cached`), in the order it asked; files not on disk are not asked.
    [Fact]
    public async Task RSec9_TrackedFiles_AreEachNamedAsGitHasThem_InTheOrderAsked()
    {
        repository.Write(".tenet/tenet.db", "planted");
        repository.Write(".tenet/tenet.db-wal", "local");
        repository.Write(".tenet/logs/tenet-1.log", "planted");
        await PlantAsync(".TENET/Tenet.DB");
        await PlantAsync(".tenet/LOGS/tenet-1.log");

        var tracked = await Guard().TrackedAsync([".tenet/logs/tenet-1.log", ".tenet/tenet.db-wal", ".tenet/tenet.db", ".tenet/tenet.db-shm"], Token);

        Assert.True(tracked.IsSuccess, tracked.IsSuccess ? null : tracked.Error.Message);
        Assert.Equal(
            [new TrackedFile(".tenet/logs/tenet-1.log", ".tenet/LOGS/tenet-1.log"), new TrackedFile(".tenet/tenet.db", ".TENET/Tenet.DB")],
            tracked.Value);
        Assert.Single(git.Requests, request => request.Arguments.Contains("ls-files"));
    }

    // A file in a folder below .tenet (a log in .tenet/logs) is asked about under every spelling of each part of its
    // path: the short name of .tenet, of the folder and of the file itself (SPEC.md §5.7, §7.15).
    [Theory]
    [InlineData("TENET~1/logs/tenet-1.log")]
    [InlineData(".tenet/LOGS~1/tenet-1.log")]
    [InlineData(".tenet/logs/TENET-~1.LOG")]
    [InlineData("tenet~1/logs~1/tenet-~1.log")]
    public async Task RSec9_AFileInAFolderBelowDotTenet_CommittedUnderAnyShortNameSpelling_IsRefused(string committedAs)
    {
        repository.Write(".tenet/logs/tenet-1.log", "planted");
        await PlantAsync(committedAs);

        var checkedFiles = await Guard(LogShortNames()).CheckAsync([".tenet/logs/tenet-1.log"], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains($"{committedAs} is tracked by git", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    // Git does not list the files inside a submodule, so a gitlink at a folder holding a checked file (any spelling)
    // refuses it, as a gitlink at .tenet refuses the database.
    [Theory]
    [InlineData(".tenet/logs")]
    [InlineData("TENET~1/LOGS~1")]
    public async Task RSec9_AGitlinkAtTheFolderOfAFile_RefusesIt(string gitlink)
    {
        var head = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},{gitlink}");
        repository.Write(".tenet/logs/tenet-1.log", "planted");

        var checkedFiles = await Guard(LogShortNames()).CheckAsync([".tenet/logs/tenet-1.log"], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains(".tenet/logs is a git submodule or nested repository", checkedFiles.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RSec9_ANestedRepositoryInTheFolderOfAFile_IsRefused_BeforeAnyGitProcess()
    {
        repository.Write(".tenet/logs/tenet-1.log", "planted");
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "logs", ".git"));

        var checkedFiles = await Guard().CheckAsync([".tenet/logs/tenet-1.log"], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains(".tenet/logs is a git submodule or nested repository", checkedFiles.Error.Message, StringComparison.Ordinal);
        Assert.Empty(git.Requests);
    }

    // SPEC.md §5.7 (owner decision 2026-11-27): a submodule deeper inside .tenet does not hold the database.
    [Fact]
    public async Task RSec9_AGitlinkInAFolderBelowDotTenet_DoesNotRefuseTheDatabase()
    {
        var head = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},.tenet/logs");
        repository.Write(".tenet/tenet.db", "x");

        var checkedFiles = await CheckAsync();

        Assert.True(checkedFiles.IsSuccess, checkedFiles.IsSuccess ? null : checkedFiles.Error.Message);
    }

    // SPEC.md §7.15 (owner decision 2026-12-08): a folder the caller names is asked about even when it holds no file on
    // disk, so `--purge` refuses a submodule at .tenet/logs that is empty or not checked out.
    [Theory]
    [InlineData(".tenet/logs")]
    [InlineData("TENET~1/LOGS~1")]
    public async Task RSec9_AGitlinkAtANamedFolder_WithNoFileInIt_IsRefused(string gitlink)
    {
        var head = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},{gitlink}");
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "logs"));
        repository.Write(".tenet/tenet.db", "x");

        var tracked = await Guard(LogShortNames()).TrackedAsync(Database, [".tenet/logs"], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, tracked.Error.Code);
        Assert.Contains(".tenet/logs is a git submodule or nested repository", tracked.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RSec9_ANestedRepositoryAtANamedFolder_WithNoFileInIt_IsRefused_BeforeAnyGitProcess()
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "logs", ".git"));
        repository.Write(".tenet/tenet.db", "x");

        var tracked = await Guard().TrackedAsync(Database, [".tenet/logs"], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, tracked.Error.Code);
        Assert.Contains(".tenet/logs is a git submodule or nested repository", tracked.Error.Message, StringComparison.Ordinal);
        Assert.Empty(git.Requests);
    }

    // A submodule's checkout has a .git FILE, not a folder; it is refused the same way.
    [Fact]
    public async Task RSec9_AGitFileAtANamedFolder_WithNoFileInIt_IsRefused_BeforeAnyGitProcess()
    {
        repository.Write(".tenet/logs/.git", "gitdir: ../../elsewhere\n");
        repository.Write(".tenet/tenet.db", "x");

        var tracked = await Guard().TrackedAsync(Database, [".tenet/logs"], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, tracked.Error.Code);
        Assert.Contains(".tenet/logs is a git submodule or nested repository", tracked.Error.Message, StringComparison.Ordinal);
        Assert.Empty(git.Requests);
    }

    [Fact]
    public async Task AFolderOutsideDotTenet_IsAnArgumentErrorNamingFolders()
    {
        var thrown = await Assert.ThrowsAsync<ArgumentException>(() => Guard().TrackedAsync(Database, ["logs"], Token));

        Assert.Equal("folders", thrown.ParamName);
    }

    [Fact]
    public async Task AFileOutsideDotTenet_IsAnArgumentErrorNamingFiles()
    {
        var thrown = await Assert.ThrowsAsync<ArgumentException>(() => Guard().TrackedAsync(["tenet.db"], [".tenet/logs"], Token));

        Assert.Equal("files", thrown.ParamName);
    }

    [Fact]
    public async Task RSec9_APlainNamedFolder_IsAccepted()
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "logs"));
        repository.Write(".tenet/tenet.db", "x");

        var tracked = await Guard().TrackedAsync(Database, [".tenet/logs"], Token);

        Assert.True(tracked.IsSuccess, tracked.IsSuccess ? null : tracked.Error.Message);
        Assert.Empty(tracked.Value);
    }

    [Fact]
    public async Task RSec9_AShortNameOfTheFolderOfAFileThatCannotBeRead_FailsClosed()
    {
        repository.Write(".tenet/logs/tenet-1.log", "planted");
        var failing = new FailingShortNames(Path.GetFullPath(Path.Combine(repository.Root, ".tenet", "logs")));

        var checkedFiles = await Guard(failing).CheckAsync([".tenet/logs/tenet-1.log"], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, checkedFiles.Error.Code);
        Assert.Contains("no short name for", checkedFiles.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(git.Requests, request => request.Arguments.Contains("ls-files"));
    }

    [Fact]
    public async Task AGitFailure_IsItsError()
    {
        var notARepository = Directory.CreateDirectory(Path.Combine(repository.Outside, "plain")).FullName;
        Directory.CreateDirectory(Path.Combine(notARepository, ".tenet"));

        var checkedFiles = await new CommittedFileGuard(new Tenet.Core.Git.GitIndex(git, GitLocators.OnPath(), notARepository), NoShortNames, notARepository)
            .CheckAsync(Database, Token);

        Assert.Equal(ErrorCode.GitFailed, checkedFiles.Error.Code);
    }

    // Puts a planted blob into the index under the given path, as a hostile commit would.
    private async Task PlantAsync(string indexPath)
    {
        var blob = (await repository.GitOutputAsync("planted database"u8.ToArray(), "hash-object", "-w", "--stdin")).StandardOutput.Trim();
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"100644,{blob},{indexPath}");
    }

    private Task<Result> CheckAsync(IShortNames? shortNames = null) => Guard(shortNames).CheckAsync(Database, Token);

    private CommittedFileGuard Guard(IShortNames? shortNames = null) =>
        new(new Tenet.Core.Git.GitIndex(git, GitLocators.OnPath(), repository.Root), shortNames ?? NoShortNames, repository.Root);

    // Short names for .tenet, .tenet/logs and .tenet/logs/tenet-1.log, as Windows could give them.
    private FakeShortNames LogShortNames() => new(new()
    {
        [Path.GetFullPath(Path.Combine(repository.Root, ".tenet"))] = "TENET~1",
        [Path.GetFullPath(Path.Combine(repository.Root, ".tenet", "logs"))] = "LOGS~1",
        [Path.GetFullPath(Path.Combine(repository.Root, ".tenet", "logs", "tenet-1.log"))] = "TENET-~1.LOG",
    });

    /// <summary>Short names from a fixed table of full paths; none for any other path.</summary>
    private sealed class FakeShortNames(Dictionary<string, string> names) : IShortNames
    {
        public Result<string?> Of(string fullPath) => Result<string?>.Success(names.GetValueOrDefault(Path.GetFullPath(fullPath)));
    }

    /// <summary>A short-name lookup that fails for one full path, as Windows can for an existing file; none elsewhere.</summary>
    private sealed class FailingShortNames(string failingPath) : IShortNames
    {
        public Result<string?> Of(string fullPath) =>
            string.Equals(Path.GetFullPath(fullPath), failingPath, StringComparison.OrdinalIgnoreCase)
                ? Result<string?>.Failure(new Error(ErrorCode.FileWriteFailed, $"no short name for {fullPath}"))
                : Result<string?>.Success(null);
    }
}
