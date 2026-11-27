using System.Runtime.InteropServices;
using Tenet.Core.Results;

namespace Tenet.Core.Repository;

/// <summary>Asks Windows for the 8.3 short path of <paramref name="longPath"/> into <paramref name="buffer"/> (<c>GetShortPathNameW</c>).</summary>
internal delegate uint ShortPathLookup(string longPath, char[] buffer, out int error);

/// <summary>
/// The 8.3 short names Windows gives files and folders (<c>GetShortPathNameW</c>, SPEC.md §5.7); none on other systems.
/// The path is asked with the <c>\\?\</c> long-path prefix, so a deep repository still gets its answer, and a lookup that
/// fails while the file or folder may exist is a failure, never "no short name" (owner decision 2026-11-26).
/// </summary>
public sealed partial class Win32ShortNames : IShortNames
{
    // The longest path the wide-character file functions accept, and its ending NUL.
    private const int MaximumPathLength = 32_767 + 1;

    // Enough for most paths; a longer answer is asked again with the length Windows names.
    private const int FirstBufferLength = 512;

    // A buffer too small once is grown once; a path that keeps growing (renamed meanwhile) is a failure.
    private const int MaxAttempts = 3;

    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;

    private const string LongPathPrefix = @"\\?\";
    private const string DevicePrefix = @"\\.\";
    private const string UncPrefix = @"\\";
    private const string LongUncPrefix = @"\\?\UNC\";

    private readonly ShortPathLookup lookup;

    /// <summary>Asks Windows itself.</summary>
    public Win32ShortNames()
        : this(NativeLookup)
    {
    }

    internal Win32ShortNames(ShortPathLookup lookup) => this.lookup = lookup;

    /// <inheritdoc />
    public Result<string?> Of(string fullPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullPath);
        if (!OperatingSystem.IsWindows())
        {
            return Result<string?>.Success(null);
        }

        var path = Path.GetFullPath(fullPath);
        var asked = WithLongPathPrefix(path);
        var buffer = new char[FirstBufferLength];
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var length = lookup(asked, buffer, out var error);
            if (length == 0)
            {
                // Only "not found" for a path that is really not there means there is nothing to name.
                return error is ErrorFileNotFound or ErrorPathNotFound && !File.Exists(path) && !Directory.Exists(path)
                    ? Result<string?>.Success(null)
                    : Failed(path, $"error {error}");
            }

            if (length < buffer.Length)
            {
                return Result<string?>.Success(ShortNameIn(new string(buffer, 0, (int)length), path));
            }

            // Too small: the answer is the length needed, with its ending NUL.
            if (length > MaximumPathLength)
            {
                break;
            }

            buffer = new char[length];
        }

        return Failed(path, "the short path did not fit");
    }

    // The last part of the short path, when it differs from the name itself.
    private static string? ShortNameIn(string shortPath, string path)
    {
        var shortName = Path.GetFileName(shortPath);
        return shortName.Length == 0 || shortName.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase) ? null : shortName;
    }

    private static string WithLongPathPrefix(string path) =>
        path.StartsWith(LongPathPrefix, StringComparison.Ordinal) || path.StartsWith(DevicePrefix, StringComparison.Ordinal)
            ? path
            : path.StartsWith(UncPrefix, StringComparison.Ordinal)
                ? LongUncPrefix + path[UncPrefix.Length..]
                : LongPathPrefix + path;

    private static Result<string?> Failed(string path, string reason) => Result<string?>.Failure(new Error(
        ErrorCode.FileWriteFailed,
        $"Windows could not give the 8.3 short name of {path} ({reason}), so Tenet cannot tell whether git tracks it under that name; a repository is untrusted, so Tenet refuses the database. Check the folder's permissions and run Tenet again."));

    private static uint NativeLookup(string longPath, char[] buffer, out int error)
    {
        var length = GetShortPathName(longPath, buffer, (uint)buffer.Length);
        error = length == 0 ? Marshal.GetLastPInvokeError() : 0;
        return length;
    }

    // kernel32 is loaded from System32 only, never from a folder a repository or the user controls.
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "GetShortPathNameW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetShortPathName(string longPath, [Out] char[] shortPath, uint length);
}
