using System.Diagnostics;
using System.Xml.Linq;
using Tenet.Core.Tests.Architecture;

namespace Tenet.Cli.Tests;

/// <summary>R-VER-1: the version comes from one place in the build, and that is what <c>tenet --version</c> prints.</summary>
public sealed class VersionTests
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(30);

    // Runs the real tenet program built next to the tests. In-process, --version would print the version of the
    // test assembly (the entry assembly under xUnit v3), not tenet's.
    [Fact]
    public void RVer1_TenetVersion_PrintsTheBuildVersion_Exactly()
    {
        var startInfo = new ProcessStartInfo(TenetExecutable())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("--version");

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("tenet did not start.");
        var output = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(ProcessTimeout), "tenet --version did not exit in time.");

        Assert.Equal(0, process.ExitCode);
        Assert.Equal(BuildVersion(), output.Trim());
    }

    [Fact]
    public void RVer1_BuildVersion_IsSemanticVersion()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", BuildVersion());
    }

    // The single source of the version: <Version> in Directory.Build.props at the repository root.
    private static string BuildVersion()
    {
        var props = XDocument.Load(Path.Combine(RepositoryRoot.Find(), "Directory.Build.props"));
        var versions = props.Descendants("Version").Select(element => element.Value.Trim()).ToList();
        return Assert.Single(versions);
    }

    private static string TenetExecutable()
    {
        var name = OperatingSystem.IsWindows() ? "tenet.exe" : "tenet";
        var path = Path.Combine(AppContext.BaseDirectory, name);
        Assert.True(File.Exists(path), $"{name} not found next to the tests in {AppContext.BaseDirectory}.");
        return path;
    }
}
