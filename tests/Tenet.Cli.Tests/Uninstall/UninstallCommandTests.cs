using Tenet.Cli.Tests.Init;
using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Uninstall;

// `tenet uninstall [--purge]` through the command line (SPEC.md §2, §4): parsing, finding the repository, exit codes.
[Trait("Category", "Integration")]
public sealed class UninstallCommandTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public void FR20_UninstallFromASubfolder_CleansTheRepositoryRoot_ExitZero()
    {
        Assert.Equal(0, Run(["init"], repository.Root).ExitCode);
        var subfolder = Directory.CreateDirectory(repository.PathOf(Path.Combine("src", "app"))).FullName;

        var (exitCode, output, error) = Run(["uninstall"], subfolder);

        Assert.True(exitCode == 0, output + error);
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.False(repository.Exists(".claude/settings.json"));
        Assert.Contains("tenet uninstall: removed:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FR20_PurgeOption_IsParsed()
    {
        repository.Write(".tenet/tenet.db", "db");

        var (exitCode, output, error) = Run(["uninstall", "--purge"], repository.Root);

        Assert.True(exitCode == 0, output + error);
        Assert.False(repository.Exists(".tenet/tenet.db"));
    }

    [Fact]
    public void FR20_SomethingRefused_ExitsOne_AndSaysWhyOnStderr()
    {
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\ntenet hook git pre-commit # tenet\n");

        var (exitCode, _, error) = Run(["uninstall"], repository.Root);

        Assert.Equal(1, exitCode);
        Assert.StartsWith("tenet uninstall: refused:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownOption_IsAUsageError_ExitTwo()
    {
        Assert.Equal(0, Run(["init"], repository.Root).ExitCode);

        var (exitCode, _, _) = Run(["uninstall", "--bogus"], repository.Root);

        Assert.Equal(2, exitCode);
        Assert.True(repository.Exists(".git/hooks/pre-commit"));
    }

    [Fact]
    public void OutsideARepository_IsRefused_ExitOne()
    {
        var folder = Directory.CreateDirectory(Path.Combine(repository.Outside, "not-a-repo")).FullName;

        var (exitCode, _, error) = Run(["uninstall"], folder);

        Assert.Equal(1, exitCode);
        Assert.Contains("tenet uninstall: refused: this folder is not inside a git repository", error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public void InternalFailure_ExitsThree()
    {
        var (exitCode, _, error) = Run(["uninstall"], "bad\0folder");

        Assert.Equal(3, exitCode);
        Assert.StartsWith("tenet: internal error", error, StringComparison.Ordinal);
    }

    private (int ExitCode, string Output, string Error) Run(string[] args, string workingDirectory)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), repository.ConfigHome, repository.ConfigHome, repository.ConfigHome);
        var exitCode = CompositionRoot.Run(args, new CliEnvironment(output, error, workingDirectory, folders, new ClaudeHome(null, null)));
        return (exitCode, output.ToString(), error.ToString());
    }
}
