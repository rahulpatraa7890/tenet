using System.CommandLine;

namespace Tenet.Cli.Tests;

public sealed class CompositionRootTests
{
    [Fact]
    public void VersionOption_PrintsVersion_AndExitsZero()
    {
        var output = new StringWriter();
        var rootCommand = CompositionRoot.CreateRootCommand();

        var exitCode = rootCommand.Parse(["--version"]).Invoke(new InvocationConfiguration { Output = output });

        Assert.Equal(0, exitCode);
        Assert.Matches(@"^\d+\.\d+\.\d+", output.ToString().Trim());
    }
}
