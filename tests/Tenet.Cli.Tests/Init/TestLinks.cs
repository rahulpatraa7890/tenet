using System.Diagnostics;

namespace Tenet.Cli.Tests.Init;

/// <summary>Creates the links a hostile repository could contain (R-TEST-11).</summary>
internal static class TestLinks
{
    // A junction needs no admin rights on Windows; elsewhere a directory symbolic link needs none either.
    public static void Directory(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateSymbolicLink(link, target);
            return;
        }

        var startInfo = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("cmd did not start.");
        process.WaitForExit(TimeSpan.FromSeconds(30));
        Assert.True(process.ExitCode == 0, "mklink /J failed: " + process.StandardError.ReadToEnd());
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }

    /// <summary>A file symbolic link; the test is skipped where the machine does not allow one (Windows without developer mode).</summary>
    public static void File(string link, string target)
    {
        try
        {
            System.IO.File.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("This machine does not allow creating a file symbolic link: " + exception.Message);
        }
    }
}
