using System.Text.Json;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Doctor;

// `tenet doctor [--format text|json]` through the command line (SPEC.md §2, §4, §7.14): parsing and exit codes.
[Trait("Category", "Integration")]
public sealed class DoctorCommandTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public void FR20_AfterInit_ExitZero()
    {
        Assert.Equal(0, Run(["init"], repository.Root).ExitCode);

        var (exitCode, output, error) = Run(["doctor"], repository.Root);

        Assert.True(exitCode == 0, output + error);
        Assert.StartsWith("ok", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FR20_SomethingFails_ExitOne()
    {
        var (exitCode, output, _) = Run(["doctor"], repository.Root);

        Assert.Equal(1, exitCode);
        Assert.Contains("fail tenet-folder: ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FR20_FormatJson_PrintsTheJsonReport()
    {
        var (_, output, _) = Run(["doctor", "--format", "json"], repository.Root);

        using var report = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, report.RootElement.GetProperty("checks").ValueKind);
    }

    [Fact]
    public void UnknownFormat_IsAUsageError_ExitTwo()
    {
        var (exitCode, _, _) = Run(["doctor", "--format", "xml"], repository.Root);

        Assert.Equal(2, exitCode);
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
