using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Init;

// `tenet init` through the command line (SPEC.md §2, §4): parsing, finding the repository, and the exit codes.
[Trait("Category", "Integration")]
public sealed class InitCommandTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public void FR16_InitFromASubfolder_SetsUpTheRepositoryRoot_ExitZero()
    {
        var subfolder = Directory.CreateDirectory(repository.PathOf(Path.Combine("src", "app"))).FullName;

        var (exitCode, output, error) = Run(["init"], subfolder);

        Assert.True(exitCode == 0, output + error);
        Assert.True(repository.Exists(".tenet/config.yml"));
        Assert.False(Directory.Exists(Path.Combine(subfolder, ".tenet")));
    }

    // SPEC.md §7.13 (owner decision 2026-11-26, T1.13): git calls use .tenet/empty-attributes, which Tenet keeps empty.
    [Fact]
    public void FR19_Init_UsesTheEmptyAttributesFileInsideDotTenet()
    {
        var (exitCode, output, error) = Run(["init"], repository.Root);

        Assert.True(exitCode == 0, output + error);
        Assert.Equal(0, new FileInfo(repository.PathOf(Path.Combine(".tenet", "empty-attributes"))).Length);
    }

    // A repository that committed content into that file cannot name a filter through it: init empties it first.
    [Fact]
    public void FR19_Init_EmptiesACommittedAttributesFile()
    {
        Directory.CreateDirectory(repository.PathOf(".tenet"));
        File.WriteAllText(repository.PathOf(Path.Combine(".tenet", "empty-attributes")), "* filter=evil\n");

        Run(["init"], repository.Root);

        Assert.Equal(0, new FileInfo(repository.PathOf(Path.Combine(".tenet", "empty-attributes"))).Length);
    }

    [Fact]
    public void FR16_NoHooksOption_IsParsed()
    {
        var (exitCode, _, _) = Run(["init", "--no-hooks"], repository.Root);

        Assert.Equal(0, exitCode);
        Assert.False(repository.Exists(".claude/settings.json"));
    }

    [Fact]
    public void UnknownOption_IsAUsageError_ExitTwo()
    {
        var (exitCode, _, _) = Run(["init", "--bogus"], repository.Root);

        Assert.Equal(2, exitCode);
        Assert.False(repository.Exists(".tenet/config.yml"));
    }

    [Fact]
    public void OutsideARepository_IsRefused_ExitOne()
    {
        var folder = Directory.CreateDirectory(Path.Combine(repository.Outside, "not-a-repo")).FullName;

        var (exitCode, _, error) = Run(["init"], folder);

        Assert.Equal(1, exitCode);
        Assert.Contains("not inside a git repository", error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public void InternalFailure_ExitsThree()
    {
        var (exitCode, _, error) = Run(["init"], "bad\0folder");

        Assert.Equal(3, exitCode);
        Assert.StartsWith("tenet: internal error", error, StringComparison.Ordinal);
    }

    private (int ExitCode, string Output, string Error) Run(string[] args, string workingDirectory)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), repository.ConfigHome, repository.ConfigHome, repository.ConfigHome);
        var exitCode = CompositionRoot.Run(args, new CliEnvironment(output, error, workingDirectory, folders));
        return (exitCode, output.ToString(), error.ToString());
    }
}
