using System.Runtime.InteropServices;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.RuleTest;

// DECISIONS P3-3 (d): Tenet.Cli ships the pinned ast-grep and Tenet's fixed config beside tenet. The build copies them
// into the output of Tenet.Cli, and from there into this test project's output, which is where these tests look.
public sealed class BundledAstGrepTests
{
    [Fact]
    public void TheEnginePaths_PointBesideTheRunningExecutable()
    {
        var paths = BundledAstGrep.Beside(AppContext.BaseDirectory);

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "ast-grep.exe" : "ast-grep"), paths.Binary);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "sgconfig.yml"), paths.Config);
    }

    [Fact]
    public void TheBuild_CopiesThePinnedBinaryAndTheFixedConfig_BesideTenet()
    {
        var paths = BundledAstGrep.Beside(AppContext.BaseDirectory);
        var tools = Path.Combine(RepositoryRoot.Find(), "tools", "ast-grep");

        Assert.Equal(
            File.ReadAllBytes(Path.Combine(tools, RuntimeInformation.RuntimeIdentifier, Path.GetFileName(paths.Binary))),
            File.ReadAllBytes(paths.Binary));
        Assert.Equal(File.ReadAllText(Path.Combine(tools, "sgconfig.yml")), File.ReadAllText(paths.Config));
    }

    [Fact]
    public void AnEngineFailure_WithTheBinaryMissing_NamesItAndSaysToReinstall()
    {
        var nowhere = Path.Combine(Path.GetTempPath(), "tenet-no-install-" + Guid.NewGuid().ToString("N"));
        var paths = BundledAstGrep.Beside(nowhere);

        var message = BundledAstGrep.Explain(new Error(ErrorCode.ProcessStartFailed, "Could not start."), paths);

        Assert.Contains(paths.Binary, message, StringComparison.Ordinal);
        Assert.Contains("reinstall", message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEngineFailure_WithTheBinaryPresent_IsShownAsItIs()
    {
        var paths = BundledAstGrep.Beside(AppContext.BaseDirectory);

        Assert.Equal("ast-grep timed out.", BundledAstGrep.Explain(new Error(ErrorCode.Timeout, "ast-grep timed out."), paths));
    }
}
