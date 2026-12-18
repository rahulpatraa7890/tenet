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

    // R-SEC-16, SPEC.md §7.11: 4 MiB is read; one byte more is refused (above).
    [Fact]
    public void Read_ExactlyTheLimit_IsRead()
    {
        var path = Path.Combine(root, "limit.txt");
        File.WriteAllBytes(path, Enumerable.Repeat((byte)'a', GuardedFiles.MaxFileBytes).ToArray());

        var result = files.ReadText(root, path);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(GuardedFiles.MaxFileBytes, result.Value!.Length);
    }

    // A caller may name a smaller limit (installed.yml, config.yml: 64 KiB); it is enforced while reading the same way.
    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Read_WithASmallerLimit_JustOverIsNotEditable(int size, bool accepted)
    {
        var path = Path.Combine(root, "small.txt");
        File.WriteAllBytes(path, Enumerable.Repeat((byte)'a', size).ToArray());

        var result = files.ReadText(root, path, maxBytes: 100);

        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted)
        {
            Assert.Equal(ErrorCode.FileNotEditable, result.Error.Code);
        }
    }

    // Owner decision Q7 (2026-12-08): a FIFO in place of a file is never opened, since opening one for reading waits
    // for a writer. It reports a length of 0 and reads as empty text.
    [Fact]
    public async Task Read_AFifo_IsNotOpened()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no FIFO in the file system; this runs on Linux and macOS.");
        var path = Path.Combine(root, "AGENTS.md");
        Assert.Equal(0, await Fifo.CreateAsync(path));

        var read = Task.Run(() => files.ReadText(root, path), TestContext.Current.CancellationToken);
        var finished = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Same(read, finished);
        Assert.Equal(string.Empty, (await read).Value);
    }

    // R-SEC-17, SPEC.md §5.7: a failure at any step before the move leaves the old file byte for byte, and the
    // temporary file is removed.
    [Theory]
    [InlineData("CreateTemporary")]
    [InlineData("Write")]
    [InlineData("Flush")]
    [InlineData("SetMode")]
    [InlineData("Move")]
    public void RSec17_AFailureBeforeTheMove_LeavesTheOldFileByteForByte(string failing)
    {
        var path = Path.Combine(root, "settings.json");
        byte[] old = [0xEF, 0xBB, 0xBF, (byte)'{', (byte)'\r', (byte)'\n', (byte)'}', 0x00, 0xFF];
        File.WriteAllBytes(path, old);

        var result = FailingAt(Enum.Parse<WriteStep>(failing)).WriteText(root, path, "{ \"new\": true }\n", executable: false);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileWriteFailed, result.Error.Code);
        Assert.Equal(old, File.ReadAllBytes(path));
        Assert.Equal(["settings.json"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    // A new file is not created when a step fails, and no temporary file is left.
    [Theory]
    [InlineData("CreateTemporary")]
    [InlineData("Write")]
    [InlineData("Flush")]
    [InlineData("SetMode")]
    [InlineData("Move")]
    public void RSec17_AFailureBeforeTheMove_CreatesNoNewFile(string failing)
    {
        var path = Path.Combine(root, "new.txt");

        var result = FailingAt(Enum.Parse<WriteStep>(failing)).WriteText(root, path, "text", executable: true);

        Assert.False(result.IsSuccess);
        Assert.Empty(Directory.GetFiles(root));
    }

    // Text that cannot be written as UTF-8 (a lone surrogate) is refused before any file is made: the old file stays
    // byte for byte and no temporary file is left.
    [Fact]
    public void RSec17_TextThatCannotBeEncoded_IsRefusedBeforeAnyFileIsMade()
    {
        var path = Path.Combine(root, "AGENTS.md");
        File.WriteAllText(path, "old\n");

        var result = files.WriteText(root, path, "new \uD800 text\n", executable: false);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileNotEditable, result.Error.Code);
        Assert.Equal("old\n", File.ReadAllText(path));
        Assert.Equal(["AGENTS.md"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    private static GuardedFiles FailingAt(WriteStep failing) => new(step =>
    {
        if (step == failing)
        {
            throw new IOException("injected failure at " + step);
        }
    });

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

    // The temporary copy of a private file is never readable by others, not even before its mode is set: it is created
    // with the old file's mode (the umask can only take more away).
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Write_ExistingPrivateFile_TemporaryFileIsCreatedPrivateOnUnix()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file mode; this runs on Linux and macOS.");
        var path = Path.Combine(root, "private");
        File.WriteAllText(path, "old\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        UnixFileMode? modeWhileWriting = null;
        var observing = new GuardedFiles(step =>
        {
            if (step == WriteStep.Write)
            {
                var temporary = Directory.GetFiles(root, ".private.tenet-*.tmp").Single();
                modeWhileWriting = File.GetUnixFileMode(temporary);
            }
        });

        Assert.True(observing.WriteText(root, path, "new\n", executable: false).IsSuccess);

        Assert.Equal(UnixFileMode.None, modeWhileWriting & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    // DECISIONS P3-9 (w): CreateText is the whole-file write that never replaces a file (a new rule file).
    [Fact]
    public void Create_NewFile_CreatesItsFoldersAndTheExactText()
    {
        var path = Path.Combine(root, "a", "b", "new.yml");

        var result = files.CreateText(root, path, "one\n");

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal("one\n", File.ReadAllText(path));
    }

    [Fact]
    public void Create_ExistingFile_FailsWithFileExists_AndKeepsIt()
    {
        var path = Path.Combine(root, "x.yml");
        File.WriteAllText(path, "old");

        var result = files.CreateText(root, path, "new");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileExists, result.Error.Code);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal(["x.yml"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    // A file that appears after the first check, just before the move, is still not replaced.
    [Fact]
    public void Create_AFileThatAppearsBeforeTheMove_IsNotReplaced()
    {
        var path = Path.Combine(root, "x.yml");
        var racing = new GuardedFiles(step =>
        {
            if (step == WriteStep.Move)
            {
                File.WriteAllText(path, "theirs");
            }
        });

        var result = racing.CreateText(root, path, "mine");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileExists, result.Error.Code);
        Assert.Equal("theirs", File.ReadAllText(path));
        Assert.Equal(["x.yml"], Directory.GetFiles(root).Select(Path.GetFileName));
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
