using System.Diagnostics;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Repository;

// SPEC.md §7.1 step 2: the repository root is found from the hook's cwd, and a repository without .tenet/ is left alone.
// R-SEC-6: Tenet writes inside .tenet/ only and never through a link; a repository is untrusted, so a link it commits at
// .tenet or the database must not redirect a write outside it (R-TEST-11).
public sealed class TenetFolderTests : IDisposable
{
    private readonly string temp = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "tenet-tests", Guid.NewGuid().ToString("N"))).FullName;

    private string Repo => Path.Combine(temp, "repo");

    public void Dispose()
    {
        // A junction is removed on its own first; deleting it as part of the tree is refused on Windows.
        var link = new DirectoryInfo(Path.Combine(Repo, ".tenet"));
        if (link.LinkTarget is not null)
        {
            link.Delete();
        }

        Directory.Delete(temp, recursive: true);
    }

    [Fact]
    public void FR01_FindRoot_FromASubfolder_ReturnsTheRepositoryRoot()
    {
        MakeRepo(Repo, withTenet: true);
        var sub = Directory.CreateDirectory(Path.Combine(Repo, "src", "deep")).FullName;

        Assert.Equal(Path.GetFullPath(Repo), TenetFolder.FindRepositoryRoot(sub));
        Assert.Equal(Path.GetFullPath(Repo), TenetFolder.FindRepositoryRoot(Repo));
    }

    // A worktree or submodule has a .git file, not a folder.
    [Fact]
    public void FR01_FindRoot_AGitFile_MarksTheRootToo()
    {
        Directory.CreateDirectory(Path.Combine(Repo, ".tenet"));
        File.WriteAllText(Path.Combine(Repo, ".git"), "gitdir: ../elsewhere\n");

        Assert.Equal(Path.GetFullPath(Repo), TenetFolder.FindRepositoryRoot(Repo));
    }

    [Fact]
    public void FR01_FindRoot_ARepositoryWithoutDotTenet_IsNull()
    {
        MakeRepo(Repo, withTenet: false);

        Assert.Null(TenetFolder.FindRepositoryRoot(Repo));
    }

    // The nearest repository decides: a nested repository without .tenet/ is not captured into its parent's database.
    [Fact]
    public void FR01_FindRoot_TheNearestRepositoryDecides()
    {
        MakeRepo(Repo, withTenet: true);
        var nested = Path.Combine(Repo, "vendor", "lib");
        MakeRepo(nested, withTenet: false);

        Assert.Null(TenetFolder.FindRepositoryRoot(nested));
    }

    [Fact]
    public void FR01_FindRoot_OutsideAnyRepository_IsNull()
    {
        Assert.Null(TenetFolder.FindRepositoryRoot(Directory.CreateDirectory(Path.Combine(temp, "plain")).FullName));
    }

    [Fact]
    public void DatabasePath_IsTenetDbInsideDotTenet()
    {
        MakeRepo(Repo, withTenet: true);

        Assert.Equal(Path.Combine(Repo, ".tenet", "tenet.db"), TenetFolder.DatabasePath(Repo).Value);
    }

    [Theory]
    [InlineData("tenet.db")]
    [InlineData("tenet.db-wal")]
    [InlineData("tenet.db-shm")]
    [InlineData("tenet.db-journal")]
    public void RSec6_DatabasePath_ADatabaseFileThatIsALink_IsRefused(string name)
    {
        MakeRepo(Repo, withTenet: true);
        var outside = Path.Combine(temp, "outside-" + name);
        CreateFileLinkOrSkip(Path.Combine(Repo, ".tenet", name), outside);

        var path = TenetFolder.DatabasePath(Repo);

        Assert.False(path.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, path.Error.Code);
        Assert.False(File.Exists(outside));
    }

    [Fact]
    public void RSec6_DatabasePath_DotTenetIsAJunction_IsRefused()
    {
        MakeRepo(Repo, withTenet: false);
        CreateDirectoryLink(Path.Combine(Repo, ".tenet"), Directory.CreateDirectory(Path.Combine(temp, "elsewhere")).FullName);

        Assert.Equal(ErrorCode.ConfigInvalid, TenetFolder.DatabasePath(Repo).Error.Code);
    }

    [Fact]
    public void DatabaseFiles_AreTheDatabaseAndItsJournals_RepositoryRelative()
    {
        Assert.Equal(
            [".tenet/tenet.db", ".tenet/tenet.db-wal", ".tenet/tenet.db-shm", ".tenet/tenet.db-journal"],
            TenetFolder.DatabaseFiles);
    }

    private static void MakeRepo(string root, bool withTenet)
    {
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        if (withTenet)
        {
            Directory.CreateDirectory(Path.Combine(root, ".tenet"));
        }
    }

    private static void CreateFileLinkOrSkip(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("This machine does not allow creating a file symbolic link: " + exception.Message);
        }
    }

    // A junction needs no admin rights on Windows; elsewhere a directory symbolic link needs none either.
    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var startInfo = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("cmd did not start.");
        process.WaitForExit(TimeSpan.FromSeconds(30));
        Assert.True(process.ExitCode == 0, "mklink /J failed: " + process.StandardError.ReadToEnd());
    }
}
