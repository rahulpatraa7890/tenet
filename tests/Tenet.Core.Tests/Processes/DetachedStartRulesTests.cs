using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

// DECISIONS P2-32 (a), (h): the rules of a detached start that need no process. Only an executable named tenet starts
// learn (case-insensitively on Windows), and clearing handle inheritance skips a handle Windows calls invalid
// (ERROR_INVALID_HANDLE, 6) as it skips a missing one, while any other refusal stops the start. The native calls are
// replaced by fakes here; the real ones run in DetachedStartTests.
public sealed class DetachedStartRulesTests
{
    private const int InvalidHandleError = 6;
    private const int AccessDeniedError = 5;

    [Theory]
    [InlineData("tenet")]
    [InlineData("tenet.exe")]
    [InlineData("/usr/local/bin/tenet")]
    public void AnExecutableNamedTenet_IsTenet(string path)
    {
        Assert.True(SystemProcessRunner.IsTenet(path));
    }

    [Theory]
    [InlineData("dotnet")]
    [InlineData("dotnet.exe")]
    [InlineData("testhost.exe")]
    [InlineData("tenet-old")]
    [InlineData("tenet.dll.exe")]
    [InlineData("")]
    public void AnyOtherExecutable_IsNotTenet(string path)
    {
        Assert.False(SystemProcessRunner.IsTenet(path));
    }

    [Fact]
    public void TheNameCase_MattersOnlyWhereFileNamesIgnoreIt()
    {
        Assert.Equal(OperatingSystem.IsWindows(), SystemProcessRunner.IsTenet("TENET.EXE"));
    }

    [Fact]
    public void Clearing_SetsEveryStandardHandleNonInheritable()
    {
        var cleared = new List<nint>();

        var result = StandardHandleInheritance.Clear(which => which, handle => { cleared.Add(handle); return true; }, () => 0);

        Assert.True(result.IsSuccess);
        Assert.Equal([-10, -11, -12], cleared);
    }

    [Fact]
    public void Clearing_SkipsAMissingHandle()
    {
        var cleared = new List<nint>();

        var result = StandardHandleInheritance.Clear(
            which => which == -11 ? 0 : which == -12 ? -1 : which, handle => { cleared.Add(handle); return true; }, () => 0);

        Assert.True(result.IsSuccess);
        Assert.Equal([-10], cleared);
    }

    [Fact]
    public void Clearing_SkipsAHandleWindowsCallsInvalid()
    {
        var tried = new List<nint>();

        var result = StandardHandleInheritance.Clear(which => which, handle => { tried.Add(handle); return handle != -11; }, () => InvalidHandleError);

        Assert.True(result.IsSuccess);
        Assert.Equal([-10, -11, -12], tried);
    }

    [Fact]
    public void Clearing_StopsAtAnyOtherRefusal()
    {
        var tried = new List<nint>();

        var result = StandardHandleInheritance.Clear(which => which, handle => { tried.Add(handle); return handle != -11; }, () => AccessDeniedError);

        Assert.Equal(ErrorCode.ProcessStartFailed, result.Error.Code);
        Assert.Contains("error 5", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal([-10, -11], tried);
    }
}
