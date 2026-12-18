using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

// DECISIONS G4-b, SPEC.md §7.13: a program Tenet starts by name is looked for only in the folders PATH lists, so a
// `git` committed to a repository (the current folder of hooks and verbs) is never run (R-SEC-9).
public sealed class PathExecutableLocatorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "tenet-tests-locator-" + Guid.NewGuid().ToString("N"));

    // Below the current folder (not in it), so a relative PATH entry can name it; nothing is ever written to the
    // current folder itself, where another test's unhardened `git` could find it.
    private readonly string belowCurrent = Path.Combine(Environment.CurrentDirectory, "tenet-tests-locator-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void FR19_TheFirstPathFolderHoldingTheProgram_IsChosen()
    {
        var first = Folder("first");
        var second = Folder("second");
        var expected = Program(first, ProgramName("git"));
        Program(second, ProgramName("git"));

        var located = Locator(Join(first, second)).Locate("git");

        Assert.True(located.IsSuccess, located.IsSuccess ? null : located.Error.Message);
        Assert.Equal(expected, located.Value);
    }

    [Fact]
    public void FR19_EmptyPathEntries_AreSkipped()
    {
        var folder = Folder("bin");
        var expected = Program(folder, ProgramName("git"));

        var located = Locator(Join("", folder, "")).Locate("git");

        Assert.True(located.IsSuccess, located.IsSuccess ? null : located.Error.Message);
        Assert.Equal(expected, located.Value);
    }

    // A relative entry ("." or "bin") names a folder below the current one, which for a hook is the repository.
    [Fact]
    public void FR19_RelativePathEntries_AreSkipped()
    {
        Directory.CreateDirectory(belowCurrent);
        Program(belowCurrent, ProgramName("git"));
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, belowCurrent);
        Assert.False(Path.IsPathFullyQualified(relative));

        var located = Locator(Join(".", relative)).Locate("git");

        AssertNotFound(located);
    }

    [Fact]
    public void FR19_AProgramFoundNowhere_IsAProcessStartFailure_NamingPath()
    {
        var located = Locator(Join(Folder("empty"))).Locate("git");

        AssertNotFound(located);
        Assert.Contains("PATH", located.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR19_NoPathVariable_FindsNothing()
    {
        var locator = new PathExecutableLocator(new Variables(null), OperatingSystem.IsWindows());

        AssertNotFound(locator.Locate("git"));
    }

    [Theory]
    [InlineData("./git")]
    [InlineData("bin/git")]
    [InlineData("..")]
    [InlineData(".")]
    public void FR19_ANameWithAFolder_IsRefused(string name)
    {
        var folder = Folder("bin");
        Program(folder, ProgramName("git"));

        AssertNotFound(Locator(Join(folder)).Locate(name));
    }

    [Theory]
    [InlineData(@"bin\git")]
    [InlineData("C:git")]
    public void FR19_OnWindows_ANameWithAFolderOrDrive_IsRefused(string name)
    {
        var folder = Folder("bin");
        Program(folder, "git.exe");

        AssertNotFound(WindowsLocator(WindowsJoin(folder)).Locate(name));
    }

    // On Windows only an .exe is started: a .cmd or .bat would run through cmd.exe, whose own parsing of the
    // arguments breaks the no-shell rule (R-AOT-5), and a bare `git` file is not a Windows program.
    [Fact]
    public void FR19_OnWindows_CmdBatAndExtensionlessFiles_AreIgnored_AndGitExeIsFound()
    {
        var scripts = Folder("scripts");
        Program(scripts, "git.cmd");
        Program(scripts, "git.bat");
        Program(scripts, "git");
        var programs = Folder("programs");
        var expected = Program(programs, "git.exe");

        var located = WindowsLocator(WindowsJoin(scripts, programs)).Locate("git");

        Assert.True(located.IsSuccess, located.IsSuccess ? null : located.Error.Message);
        Assert.Equal(expected, located.Value);
    }

    [Theory]
    [InlineData("git.cmd")]
    [InlineData("git.bat")]
    [InlineData("git.com")]
    public void FR19_OnWindows_ANameWithAnotherExtension_IsRefused(string name)
    {
        var folder = Folder("bin");
        Program(folder, name);

        AssertNotFound(WindowsLocator(WindowsJoin(folder)).Locate(name));
    }

    [Fact]
    public void FR19_OnWindows_ANameEndingInExe_IsFoundAsItIs()
    {
        var folder = Folder("bin");
        var expected = Program(folder, "git.exe");

        var located = WindowsLocator(WindowsJoin(folder)).Locate("git.exe");

        Assert.True(located.IsSuccess, located.IsSuccess ? null : located.Error.Message);
        Assert.Equal(expected, located.Value);
    }

    [Fact]
    public void FR19_OnUnix_AFileThatIsNotExecutable_IsSkipped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes; this runs on Linux and macOS.");
        var plain = Folder("plain");
        File.WriteAllText(Path.Combine(plain, "git"), "#!/bin/sh\n");
        var executable = Folder("executable");
        var expected = Program(executable, "git");

        var located = Locator(Join(plain, executable)).Locate("git");

        Assert.True(located.IsSuccess, located.IsSuccess ? null : located.Error.Message);
        Assert.Equal(expected, located.Value);
    }

    [Fact]
    public void FR19_OnUnix_OnlyANonExecutableFile_IsNotFound()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes; this runs on Linux and macOS.");
        var plain = Folder("plain");
        File.WriteAllText(Path.Combine(plain, "git"), "#!/bin/sh\n");

        AssertNotFound(Locator(Join(plain)).Locate("git"));
    }

    [Fact]
    public void FR19_AFolderNamedLikeTheProgram_IsNotAProgram()
    {
        var folder = Folder("bin");
        Directory.CreateDirectory(Path.Combine(folder, OperatingSystem.IsWindows() ? "git.exe" : "git"));

        AssertNotFound(Locator(Join(folder)).Locate("git"));
    }

    // Resolved once per locator (one per process in a hook, SPEC.md §3.3): a later change on disk is not seen.
    [Fact]
    public void TheAnswer_IsKept_ForTheLocatorsLifetime()
    {
        var folder = Folder("bin");
        var program = Program(folder, ProgramName("git"));
        var locator = Locator(Join(folder));

        var first = locator.Locate("git");
        File.Delete(program);
        var second = locator.Locate("git");

        Assert.True(second.IsSuccess, second.IsSuccess ? null : second.Error.Message);
        Assert.Equal(first.Value, second.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void ABlankName_IsABug(string name) =>
        Assert.Throws<ArgumentException>(() => Locator("").Locate(name));

    public void Dispose()
    {
        foreach (var folder in new[] { root, belowCurrent })
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private static void AssertNotFound(Result<string> located)
    {
        Assert.False(located.IsSuccess, located.IsSuccess ? $"found {located.Value}" : null);
        Assert.Equal(ErrorCode.ProcessStartFailed, located.Error.Code);
    }

    private static PathExecutableLocator Locator(string path) =>
        new(new Variables(path), OperatingSystem.IsWindows());

    private static PathExecutableLocator WindowsLocator(string path) => new(new Variables(path), windows: true);

    private static string Join(params string[] folders) => string.Join(OperatingSystem.IsWindows() ? ';' : ':', folders);

    private static string WindowsJoin(params string[] folders) => string.Join(';', folders);

    private static string ProgramName(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private string Folder(string name)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // A file the locator counts as a program on this system: on Unix it is made executable.
    private static string Program(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "#!/bin/sh\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    private sealed class Variables(string? path) : IEnvironmentVariables
    {
        public string? Get(string name) => name == "PATH" ? path : null;
    }
}
