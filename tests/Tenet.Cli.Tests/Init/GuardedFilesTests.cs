using System.Text;
using Tenet.Cli.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Init;

// R-SEC-6: init writes only where it may, never through a link, and adds to files without breaking their bytes.
public sealed class GuardedFilesTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly string outside = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly GuardedFiles files = new();

    [Fact]
    public void Read_MissingFile_IsNull()
    {
        var result = files.ReadText(root, Path.Combine(root, "a", "missing.txt"));

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Write_NewFile_CreatesItsFoldersAndTheExactText()
    {
        var path = Path.Combine(root, "a", "b", "new.txt");

        var result = files.WriteText(root, path, "one\ntwo\n", executable: false);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(Encoding.UTF8.GetBytes("one\ntwo\n"), File.ReadAllBytes(path));
        Assert.Equal("one\ntwo\n", files.ReadText(root, path).Value);
    }

    [Fact]
    public void Write_ExistingFile_ReplacesItsText()
    {
        var path = Path.Combine(root, "x.txt");
        File.WriteAllText(path, "old content that is longer");

        Assert.True(files.WriteText(root, path, "new", executable: false).IsSuccess);

        Assert.Equal("new", File.ReadAllText(path));
    }

    // The file is replaced by a new one (written beside it, then moved over it), never truncated and rewritten in
    // place: a half-written file is never seen, and a hard link to the old file elsewhere keeps its content.
    [Fact]
    public void Write_ExistingFile_IsReplacedNotRewrittenInPlace()
    {
        var path = Path.Combine(root, "x.txt");
        var hardLink = Path.Combine(outside, "x-link.txt");
        File.WriteAllText(path, "old");
        CreateHardLink(hardLink, path);

        Assert.True(files.WriteText(root, path, "new", executable: false).IsSuccess);

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal("old", File.ReadAllText(hardLink));
        Assert.Equal(["x.txt"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    [Fact]
    public void Read_KeepsAByteOrderMarkAndCarriageReturns()
    {
        var path = Path.Combine(root, "bom.txt");
        byte[] bytes = [0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n'];
        File.WriteAllBytes(path, bytes);

        var text = files.ReadText(root, path).Value!;
        Assert.True(files.WriteText(root, path, text, executable: false).IsSuccess);

        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Read_NotUtf8_IsNotEditable()
    {
        var path = Path.Combine(root, "latin1.txt");
        File.WriteAllBytes(path, [(byte)'a', 0xE9, (byte)'\n']);

        var result = files.ReadText(root, path);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileNotEditable, result.Error.Code);
    }

    [Fact]
    public void Read_TooLarge_IsNotEditable()
    {
        var path = Path.Combine(root, "big.txt");
        File.WriteAllBytes(path, new byte[GuardedFiles.MaxFileBytes + 1]);

        var result = files.ReadText(root, path);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileNotEditable, result.Error.Code);
    }

    [Fact]
    public void FR16_Write_PathOutsideTheBaseFolder_IsRefused()
    {
        var path = Path.Combine(outside, "escape.txt");

        var result = files.WriteText(root, path, "x", executable: false);

        Assert.False(result.IsSuccess);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void FR16_Write_ThroughAFolderLink_IsRefusedAndWritesNothing()
    {
        TestLinks.Directory(Path.Combine(root, ".claude"), outside);

        var result = files.WriteText(root, Path.Combine(root, ".claude", "settings.json"), "{}", executable: false);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.PathIsLink, result.Error.Code);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    [Fact]
    public void FR16_Read_ThroughAFolderLink_IsRefused()
    {
        File.WriteAllText(Path.Combine(outside, "settings.json"), "{}");
        TestLinks.Directory(Path.Combine(root, ".claude"), outside);

        var result = files.ReadText(root, Path.Combine(root, ".claude", "settings.json"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.PathIsLink, result.Error.Code);
    }

    [Fact]
    public void FR16_Write_ToAFileLink_IsRefusedAndTheTargetIsUnchanged()
    {
        var target = Path.Combine(outside, "target.txt");
        File.WriteAllText(target, "foreign");
        TestLinks.File(Path.Combine(root, "AGENTS.md"), target);

        var result = files.WriteText(root, Path.Combine(root, "AGENTS.md"), "tenet", executable: false);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.PathIsLink, result.Error.Code);
        Assert.Equal("foreign", File.ReadAllText(target));
    }

    [Fact]
    public void Write_Executable_NewFileIsExecutableOnUnix()
    {
        var path = Path.Combine(root, "hooks", "pre-commit");

        Assert.True(files.WriteText(root, path, "#!/bin/sh\n", executable: true).IsSuccess);

        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
        }
    }

    [Fact]
    public void Write_ExistingFile_KeepsItsFileModeOnUnix()
    {
        var path = Path.Combine(root, "script");
        File.WriteAllText(path, "#!/bin/sh\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.True(files.WriteText(root, path, "#!/bin/sh\necho\n", executable: false).IsSuccess);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(path));
        }
    }

    // A hard link needs no special rights: `mklink /H` on Windows, `ln` elsewhere.
    private static void CreateHardLink(string link, string target)
    {
        var startInfo = OperatingSystem.IsWindows()
            ? new System.Diagnostics.ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/H", link, target } }
            : new System.Diagnostics.ProcessStartInfo("ln") { ArgumentList = { target, link } };
        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        using var process = System.Diagnostics.Process.Start(startInfo) ?? throw new InvalidOperationException("link tool did not start.");
        process.WaitForExit(TimeSpan.FromSeconds(30));
        Assert.True(process.ExitCode == 0, "hard link failed: " + process.StandardError.ReadToEnd());
    }

    public void Dispose()
    {
        foreach (var folder in new[] { root, outside })
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (entry.LinkTarget is not null)
                {
                    entry.Delete();
                }
            }

            Directory.Delete(folder, recursive: true);
        }
    }
}
