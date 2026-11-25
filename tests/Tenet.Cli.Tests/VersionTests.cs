using System.CommandLine;
using System.Xml.Linq;

namespace Tenet.Cli.Tests;

/// <summary>R-VER-1: the version comes from one place in the build, and that is what <c>tenet --version</c> prints.</summary>
public sealed class VersionTests
{
    [Fact]
    public void RVer1_VersionOption_PrintsTheBuildVersion_Exactly()
    {
        var output = new StringWriter();

        var exitCode = CompositionRoot.CreateRootCommand()
            .Parse(["--version"])
            .Invoke(new InvocationConfiguration { Output = output });

        Assert.Equal(0, exitCode);
        Assert.Equal(BuildVersion(), output.ToString().Trim());
    }

    [Fact]
    public void RVer1_BuildVersion_IsSemanticVersion()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", BuildVersion());
    }

    // The single source of the version: <Version> in Directory.Build.props at the repository root.
    private static string BuildVersion()
    {
        var props = XDocument.Load(Path.Combine(RepositoryRoot(), "Directory.Build.props"));
        var versions = props.Descendants("Version").Select(element => element.Value.Trim()).ToList();
        return Assert.Single(versions);
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Tenet.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Tenet.slnx not found above the test binaries.");
    }
}
