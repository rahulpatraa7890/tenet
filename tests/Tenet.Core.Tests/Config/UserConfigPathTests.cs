using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Config;

// SPEC.md §5.1: the user config lives outside the repository. The folders are passed in, so no test reads the real
// home folder or the real environment (R-TEST-4).
public sealed class UserConfigPathTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-path-tests");
    private static readonly string AppData = Path.Combine(Root, "AppData", "Roaming");
    private static readonly string Xdg = Path.Combine(Root, "xdg");
    private static readonly string Home = Path.Combine(Root, "home");

    [Fact]
    public void Windows_UsesAppData()
    {
        var result = UserConfigPath.Resolve(new ConfigFolders(IsWindows: true, AppData, XdgConfigHome: Xdg, Home));

        Assert.Equal(Path.Combine(AppData, "tenet", "config.yml"), result.Value);
    }

    [Fact]
    public void Windows_WithoutAppData_IsAConfigError()
    {
        var result = UserConfigPath.Resolve(new ConfigFolders(IsWindows: true, AppData: null, Xdg, Home));

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }

    [Fact]
    public void Elsewhere_UsesXdgConfigHome()
    {
        var result = UserConfigPath.Resolve(new ConfigFolders(IsWindows: false, AppData, Xdg, Home));

        Assert.Equal(Path.Combine(Xdg, "tenet", "config.yml"), result.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/config")]
    public void Elsewhere_WithoutAUsableXdgConfigHome_UsesDotConfigInHome(string? xdgConfigHome)
    {
        var result = UserConfigPath.Resolve(new ConfigFolders(IsWindows: false, AppData, xdgConfigHome, Home));

        Assert.Equal(Path.Combine(Home, ".config", "tenet", "config.yml"), result.Value);
    }

    [Fact]
    public void Elsewhere_WithoutXdgOrHome_IsAConfigError()
    {
        var result = UserConfigPath.Resolve(new ConfigFolders(IsWindows: false, AppData, XdgConfigHome: null, Home: null));

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }
}
