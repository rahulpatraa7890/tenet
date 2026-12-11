using System.Runtime.InteropServices;
using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// Makes this process's own standard input, output and error handles non-inheritable before a detached child starts
/// (DECISIONS P2-32 (a), (h); TECH_STACK "Native calls"). On Windows <c>Process.Start</c> passes every inheritable handle
/// to the child, so without this a detached <c>tenet learn</c> would keep a hook's output pipes open and the AI tool
/// would wait for it. Other systems need nothing: .NET gives the child its own redirected descriptors and opens its own
/// with close-on-exec.
/// </summary>
internal static partial class StandardHandleInheritance
{
    private const int StandardInput = -10;
    private const int StandardOutput = -11;
    private const int StandardError = -12;
    private const uint HandleFlagInherit = 0x1;
    private const int ErrorInvalidHandle = 6;
    private static readonly nint InvalidHandle = -1;

    /// <summary>Clears the inherit flag of each standard handle this process has. ProcessStartFailed when Windows refuses.</summary>
    public static Result Clear() =>
        OperatingSystem.IsWindows()
            ? Clear(GetStdHandle, handle => SetHandleInformation(handle, HandleFlagInherit, 0), Marshal.GetLastPInvokeError)
            : Result.Success();

    /// <summary>
    /// Clears through the given native calls (tests pass fakes): a missing handle, or one Windows calls invalid
    /// (ERROR_INVALID_HANDLE), is skipped; any other refusal stops with ProcessStartFailed.
    /// </summary>
    internal static Result Clear(Func<int, nint> getStandardHandle, Func<nint, bool> makeNonInheritable, Func<int> lastError)
    {
        foreach (var which in new[] { StandardInput, StandardOutput, StandardError })
        {
            var handle = getStandardHandle(which);
            if (handle == 0 || handle == InvalidHandle || makeNonInheritable(handle))
            {
                continue;
            }

            var error = lastError();
            if (error != ErrorInvalidHandle)
            {
                return Result.Failure(new Error(
                    ErrorCode.ProcessStartFailed,
                    FormattableString.Invariant(
                        $"Windows could not make a standard handle of this process non-inheritable (error {error}), so tenet learn was not started in the background.")));
            }
        }

        return Result.Success();
    }

    // kernel32 is loaded from System32 only, never from a folder a repository or the user controls.
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "GetStdHandle", SetLastError = true)]
    private static partial nint GetStdHandle(int standardHandle);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "SetHandleInformation", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint handle, uint mask, uint flags);
}
