using System.Runtime.InteropServices;

namespace Tenet.Core.Repository;

/// <summary>The 8.3 short names Windows gives files and folders (<c>GetShortPathNameW</c>); none on other systems.</summary>
public sealed partial class Win32ShortNames : IShortNames
{
    // The longest path the wide-character file functions accept.
    private const int MaximumPathLength = 32_767;

    /// <inheritdoc />
    public string? Of(string fullPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullPath);
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var buffer = new char[MaximumPathLength];
        var length = GetShortPathName(fullPath, buffer, (uint)buffer.Length);
        if (length == 0 || length >= buffer.Length)
        {
            return null;
        }

        var shortName = Path.GetFileName(new string(buffer, 0, (int)length));
        return shortName.Length == 0 || shortName.Equals(Path.GetFileName(fullPath), StringComparison.OrdinalIgnoreCase)
            ? null
            : shortName;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetShortPathNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetShortPathName(string longPath, [Out] char[] shortPath, uint length);
}
