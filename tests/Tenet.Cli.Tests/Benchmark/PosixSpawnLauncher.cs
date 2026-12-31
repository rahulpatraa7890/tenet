using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// Starts a program on macOS with <c>posix_spawn</c> and times it, for the hook-start benchmark only (SPEC.md §7.23;
/// DECISIONS W4-f T4.12-2; TECH_STACK "Native calls"). <c>Process.Start</c> costs tens of milliseconds in the calling
/// process on a busy macOS runner, which would be counted as the hook's own start. The time runs from just before the
/// spawn, through the stdin payload, to the program's exit with all its output read, on one clock. One thread does it all
/// with <c>poll</c>, so no wait for another thread of this process is counted. The program gets only its three standard
/// descriptors, and is always reaped; one that runs past <paramref name="limit"/> is killed.
/// </summary>
/// <remarks>
/// The native calls use plain <c>DllImport</c>: <c>LibraryImport</c> generates unsafe code, which this project does not
/// allow. None of them is variadic (<c>fcntl</c>, <c>open</c>), which P/Invoke cannot call on Apple arm64.
/// </remarks>
[SupportedOSPlatform("macos")]
internal sealed class PosixSpawnLauncher(TimeSpan limit)
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    // <spawn.h>, <signal.h>, <poll.h>, <errno.h> and <unistd.h> of macOS.
    private const short SetSignalDefaults = 0x0004;
    private const short CloseOnExecByDefault = 0x4000;
    private const uint SigPipeMask = 1u << (13 - 1);
    private const short PollIn = 0x0001;
    private const short PollOut = 0x0004;
    private const int InterruptedCall = 4;
    private const int StandardInput = 0;
    private const int StandardOutput = 1;
    private const int StandardError = 2;

    // A pipe that polls as writable takes at least PIPE_BUF bytes (512 on macOS) without blocking.
    private const int PipeWriteSize = 512;

    // How often a wait for the program looks at the limit. It never delays an event, so it is not part of the time.
    private const int LimitCheckMilliseconds = 1_000;

    /// <summary>
    /// Runs <paramref name="executable"/> (a full path) with <paramref name="args"/>, exactly <paramref name="environment"/>
    /// and <paramref name="stdin"/>. A program that ends without reading its input is a normal run. The exit code of one
    /// ended by a signal is 128 plus the signal, as <c>Process.ExitCode</c> gives it.
    /// </summary>
    public TimedRun Run(
        string executable,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string> environment,
        byte[] stdin,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        string?[] argv = [executable, .. args, null];
        string?[] envp = [.. environment.Select(variable => $"{variable.Key}={variable.Value}"), null];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);

        var clock = Stopwatch.StartNew();
        using var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.None);
        using var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
        using var error = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
        int pid;
        try
        {
            pid = Spawn(argv, envp, workingDirectory, input, output, error);
        }
        finally
        {
            // Held here as well, the child's ends would keep the pipes open after it exits.
            input.DisposeLocalCopyOfClientHandle();
            output.DisposeLocalCopyOfClientHandle();
            error.DisposeLocalCopyOfClientHandle();
        }

        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        int status;
        using (timeout.Token.Register(() => Kill(pid)))
        {
            try
            {
                Exchange(input, stdin, output, stdout, error, stderr, timeout.Token);
            }
            catch
            {
                Kill(pid);
                throw;
            }
            finally
            {
                status = Reap(pid);
            }
        }

        clock.Stop();
        timeout.Token.ThrowIfCancellationRequested();
        return new TimedRun(ExitCode(status), Encoding.UTF8.GetString(stdout.ToArray()), Encoding.UTF8.GetString(stderr.ToArray()), clock.Elapsed);
    }

    private static int Spawn(
        string?[] argv, string?[] envp, string workingDirectory, AnonymousPipeServerStream input, AnonymousPipeServerStream output, AnonymousPipeServerStream error)
    {
        Check(FileActionsInit(out var actions), "posix_spawn_file_actions_init");
        try
        {
            Check(AttributesInit(out var attributes), "posix_spawnattr_init");
            try
            {
                Check(AddDup2(ref actions, Descriptor(input), StandardInput), "posix_spawn_file_actions_adddup2");
                Check(AddDup2(ref actions, Descriptor(output), StandardOutput), "posix_spawn_file_actions_adddup2");
                Check(AddDup2(ref actions, Descriptor(error), StandardError), "posix_spawn_file_actions_adddup2");
                Check(AddChangeDirectory(ref actions, workingDirectory), "posix_spawn_file_actions_addchdir_np");

                // The child gets no other descriptor of this process, and SIGPIPE, which .NET ignores, acts as usual again.
                Check(SetFlags(ref attributes, CloseOnExecByDefault | SetSignalDefaults), "posix_spawnattr_setflags");
                var signals = SigPipeMask;
                Check(SetDefaultSignals(ref attributes, ref signals), "posix_spawnattr_setsigdefault");
                Check(PosixSpawn(out var pid, argv[0]!, ref actions, ref attributes, argv, envp), "posix_spawn");
                return pid;
            }
            finally
            {
                _ = AttributesDestroy(ref attributes);
            }
        }
        finally
        {
            _ = FileActionsDestroy(ref actions);
        }
    }

    private static int Descriptor(AnonymousPipeServerStream pipe) => (int)pipe.ClientSafePipeHandle.DangerousGetHandle();

    // Writes the input and reads both outputs as each pipe is ready, so neither side can block the other. Ends when both
    // outputs are closed.
    private static void Exchange(
        AnonymousPipeServerStream input,
        byte[] stdin,
        AnonymousPipeServerStream output,
        MemoryStream stdout,
        AnonymousPipeServerStream error,
        MemoryStream stderr,
        CancellationToken cancellationToken)
    {
        const int Closed = -1;
        var written = 0;
        var buffer = new byte[16 * 1024];
        PollDescriptor[] pipes =
        [
            new() { Descriptor = Own(input), Events = PollOut },
            new() { Descriptor = Own(output), Events = PollIn },
            new() { Descriptor = Own(error), Events = PollIn },
        ];
        if (stdin.Length == 0)
        {
            pipes[0].Descriptor = Closed;
            input.Dispose();
        }

        while (pipes[1].Descriptor != Closed || pipes[2].Descriptor != Closed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Poll(pipes, (uint)pipes.Length, LimitCheckMilliseconds) < 0)
            {
                ThrowUnlessInterrupted("poll");
                continue;
            }

            if (pipes[0].Descriptor != Closed && pipes[0].Returned != 0)
            {
                var size = Math.Min(PipeWriteSize, stdin.Length - written);
                if (!TryWrite(input, stdin.AsSpan(written, size)) || (written += size) == stdin.Length)
                {
                    pipes[0].Descriptor = Closed;
                    input.Dispose();
                }
            }

            ReadIfReady(ref pipes[1], output, stdout, buffer);
            ReadIfReady(ref pipes[2], error, stderr, buffer);
        }

        static int Own(AnonymousPipeServerStream pipe) => (int)pipe.SafePipeHandle.DangerousGetHandle();

        static void ReadIfReady(ref PollDescriptor descriptor, AnonymousPipeServerStream pipe, MemoryStream text, byte[] buffer)
        {
            if (descriptor.Descriptor == Closed || descriptor.Returned == 0)
            {
                return;
            }

            var count = pipe.Read(buffer, 0, buffer.Length);
            text.Write(buffer, 0, count);
            if (count == 0)
            {
                descriptor.Descriptor = Closed;
            }
        }
    }

    // False when the program has closed its input, for example because it has ended: not an error of the run.
    private static bool TryWrite(AnonymousPipeServerStream input, ReadOnlySpan<byte> bytes)
    {
        try
        {
            input.Write(bytes);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static int Reap(int pid)
    {
        int status;
        while (WaitPid(pid, out status, 0) < 0)
        {
            ThrowUnlessInterrupted("waitpid");
        }

        return status;
    }

    // Only for a program past its limit or a failed run: it, and any git or ast-grep it started, must not outlive the test.
    private static void Kill(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // It has ended by itself.
        }
    }

    private static int ExitCode(int status)
    {
        var signal = status & 0x7F;
        return signal == 0 ? (status >> 8) & 0xFF : 128 + signal;
    }

    private static void Check(int errorCode, string call)
    {
        if (errorCode != 0)
        {
            throw new Win32Exception(errorCode, $"{call} failed: {Marshal.GetPInvokeErrorMessage(errorCode)}");
        }
    }

    private static void ThrowUnlessInterrupted(string call)
    {
        var errorCode = Marshal.GetLastPInvokeError();
        if (errorCode != InterruptedCall)
        {
            Check(errorCode, call);
        }
    }

    // struct pollfd
    [StructLayout(LayoutKind.Sequential)]
    private struct PollDescriptor
    {
        public int Descriptor;
        public short Events;
        public short Returned;
    }

    // posix_spawn_file_actions_t and posix_spawnattr_t are pointers on macOS, and sigset_t is 32 bits. LPStr is UTF-8 on macOS.
    [DllImport(LibSystem, EntryPoint = "posix_spawn")]
    private static extern int PosixSpawn(
        out int pid,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref nint fileActions,
        ref nint attributes,
        [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string?[] argv,
        [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string?[] envp);

    [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_init")]
    private static extern int FileActionsInit(out nint fileActions);

    [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_destroy")]
    private static extern int FileActionsDestroy(ref nint fileActions);

    [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_adddup2")]
    private static extern int AddDup2(ref nint fileActions, int descriptor, int newDescriptor);

    [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_addchdir_np")]
    private static extern int AddChangeDirectory(ref nint fileActions, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport(LibSystem, EntryPoint = "posix_spawnattr_init")]
    private static extern int AttributesInit(out nint attributes);

    [DllImport(LibSystem, EntryPoint = "posix_spawnattr_destroy")]
    private static extern int AttributesDestroy(ref nint attributes);

    [DllImport(LibSystem, EntryPoint = "posix_spawnattr_setflags")]
    private static extern int SetFlags(ref nint attributes, short flags);

    [DllImport(LibSystem, EntryPoint = "posix_spawnattr_setsigdefault")]
    private static extern int SetDefaultSignals(ref nint attributes, ref uint signals);

    [DllImport(LibSystem, EntryPoint = "poll", SetLastError = true)]
    private static extern int Poll([In, Out] PollDescriptor[] descriptors, uint count, int timeoutMilliseconds);

    [DllImport(LibSystem, EntryPoint = "waitpid", SetLastError = true)]
    private static extern int WaitPid(int pid, out int status, int options);
}
