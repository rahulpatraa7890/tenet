using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Repository;

// SPEC.md §5.7 (owner decisions 2026-11-26): the 8.3 short name is asked with a \\?\ long-path prefix, and a lookup that
// fails while the file or folder exists fails closed. Whether this volume gives short names is decided by
// ShortNameProbe (cmd's dir /x), never by Win32ShortNames itself.
public sealed class Win32ShortNamesTests : IDisposable
{
    private const int AccessDenied = 5;
    private const int FileNotFound = 2;

    private readonly string folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "tenet-tests-short-names-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        var root = new DirectoryInfo(@"\\?\" + folder);
        if (root.Exists)
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(@"C:\work\repo\.tenet", @"\\?\C:\work\repo\.tenet")]
    [InlineData(@"\\server\share\repo\.tenet", @"\\?\UNC\server\share\repo\.tenet")]
    [InlineData(@"\\?\C:\work\repo\.tenet", @"\\?\C:\work\repo\.tenet")]
    public void RSec9_TheLookup_GetsTheLongPathPrefix(string fullPath, string asked)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Short names exist only on Windows.");
        var seen = new List<string>();

        new Win32ShortNames((path, buffer, out error) =>
        {
            seen.Add(path);
            return Answer(@"\\?\C:\work\repo\TENET~1", buffer, out error);
        }).Of(fullPath);

        Assert.Equal([asked], seen);
    }

    // The first answer is the length the buffer needs; the lookup is asked again with a buffer of that length.
    [Fact]
    public void RSec9_ABufferTooSmall_IsRetriedWithTheLengthWindowsAsks()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Short names exist only on Windows.");
        var lengths = new List<int>();

        var shortName = new Win32ShortNames((path, buffer, out error) =>
        {
            lengths.Add(buffer.Length);
            error = 0;
            return lengths.Count == 1 ? (uint)buffer.Length + 100 : Answer(@"\\?\C:\work\TENET~1", buffer, out error);
        }).Of(@"C:\work\.tenet");

        Assert.Equal("TENET~1", shortName.Value);
        Assert.Equal(lengths[0] + 100, lengths[1]);
    }

    [Fact]
    public void RSec9_ABufferThatStaysTooSmall_FailsClosed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Short names exist only on Windows.");

        var shortName = new Win32ShortNames((path, buffer, out error) =>
        {
            error = 0;
            return (uint)buffer.Length + 1;
        }).Of(folder);

        Assert.Equal(ErrorCode.FileWriteFailed, shortName.Error.Code);
    }

    // A failed lookup for a path that exists is not "no short name": the database could be behind that name.
    [Theory]
    [InlineData(AccessDenied)]
    [InlineData(FileNotFound)]
    public void RSec9_AFailedLookupForAnExistingPath_FailsClosed(int error)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Short names exist only on Windows.");

        var shortName = new Win32ShortNames((path, buffer, out lastError) =>
        {
            lastError = error;
            return 0;
        }).Of(folder);

        Assert.Equal(ErrorCode.FileWriteFailed, shortName.Error.Code);
        Assert.Contains(folder, shortName.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AFailedLookupForAPathThatDoesNotExist_IsNoShortName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Short names exist only on Windows.");

        var shortName = new Win32ShortNames((path, buffer, out error) =>
        {
            error = FileNotFound;
            return 0;
        }).Of(Path.Combine(folder, "missing"));

        Assert.True(shortName.IsSuccess);
        Assert.Null(shortName.Value);
    }

    [Fact]
    public void ThePathThatDoesNotExist_HasNoShortName()
    {
        var shortName = new Win32ShortNames().Of(Path.Combine(folder, "missing-folder-with-a-long-name"));

        Assert.True(shortName.IsSuccess);
        Assert.Null(shortName.Value);
    }

    [Fact]
    public void AShortName_IsTheOneWindowsLists()
    {
        Assert.SkipUnless(ShortNameProbe.VolumeGivesShortNames(folder), "This volume gives no 8.3 short names (or this is not Windows).");
        var item = Directory.CreateDirectory(Path.Combine(folder, "a-folder-with-a-long-name")).FullName;

        var shortName = new Win32ShortNames().Of(item);

        Assert.Equal(ShortNameProbe.ShortNameOf(item), shortName.Value);
    }

    // Reproduced in the final review: a path of 240 characters or more had no short name, so the check failed open.
    [Fact]
    public void RSec9_ALongPath_StillGetsItsShortName()
    {
        Assert.SkipUnless(ShortNameProbe.VolumeGivesShortNames(folder), "This volume gives no 8.3 short names (or this is not Windows).");
        var deep = folder;
        while (deep.Length < 300)
        {
            deep = Path.Combine(deep, "a-nested-folder-with-a-long-name");
        }

        Directory.CreateDirectory(@"\\?\" + deep);
        var item = Path.Combine(deep, ".tenet");
        Directory.CreateDirectory(@"\\?\" + item);

        var shortName = new Win32ShortNames().Of(item);

        Assert.True(shortName.IsSuccess, shortName.IsSuccess ? null : shortName.Error.Message);
        Assert.Matches(@"^[A-Z0-9_-]{1,6}~[0-9]+$", shortName.Value);
    }

    // Writes the given short path into the buffer the way GetShortPathNameW does, returning its length.
    private static uint Answer(string shortPath, char[] buffer, out int error)
    {
        error = 0;
        shortPath.CopyTo(0, buffer, 0, shortPath.Length);
        return (uint)shortPath.Length;
    }
}
