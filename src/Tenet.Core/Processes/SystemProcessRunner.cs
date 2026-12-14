using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// The real process runner; wired only in the composition root, always inside a <see cref="TimeoutProcessRunner"/> (R-PERF-4).
/// On cancellation it kills the process and every descendant it can still find. A background grandchild whose parent
/// has already exited is orphaned and cannot be found, so it is not killed; a Job Object or process group would be
/// needed for that and is out of scope. It also starts Tenet itself detached (<see cref="IDetachedTenetStarter"/>).
/// </summary>
public sealed class SystemProcessRunner : IProcessRunner, IDetachedTenetStarter, IInteractiveProcessRunner
{
    // Decodes stdout; invalid bytes become U+FFFD in the text view while StandardOutputBytes keeps them.
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // SPEC.md §6: of stderr only the first 64 KiB is kept (only its first line is ever shown).
    private const int MaxErrorBytes = 64 * 1024;
    private const int ChunkBytes = 64 * 1024;

    private readonly Func<Result> clearInheritance;

    /// <summary>Creates the real runner.</summary>
    public SystemProcessRunner()
        : this(StandardHandleInheritance.Clear)
    {
    }

    /// <summary>Creates a runner whose detached starts clear handle inheritance with <paramref name="clearInheritance"/> (tests plant a failure).</summary>
    internal SystemProcessRunner(Func<Result> clearInheritance) => this.clearInheritance = clearInheritance;

    /// <summary>
    /// Git's per-hook variables (DECISIONS P2-32 (h)): they point git at the committing index and folders, so the detached
    /// child, whose own git calls run later, does not inherit them. Git 2.54 sets GIT_INDEX_FILE and GIT_PREFIX for
    /// post-commit; GIT_DIR and GIT_WORK_TREE in worktrees or with --git-dir; GIT_COMMON_DIR, GIT_OBJECT_DIRECTORY,
    /// GIT_ALTERNATE_OBJECT_DIRECTORIES and GIT_QUARANTINE_PATH for linked worktrees and receive hooks.
    /// </summary>
    internal static readonly IReadOnlyList<string> GitHookVariables =
    [
        "GIT_INDEX_FILE", "GIT_DIR", "GIT_WORK_TREE", "GIT_PREFIX", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_QUARANTINE_PATH",
    ];

    /// <inheritdoc />
    public async Task<Result<int>> RunInteractiveAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        // Nothing is redirected: the program draws on the developer's terminal and reads its keys (DECISIONS P3-9 (j)).
        var startInfo = new ProcessStartInfo(fileName) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Win32Exception exception)
        {
            return Result<int>.Failure(new Error(ErrorCode.ProcessStartFailed, $"Could not start '{Path.GetFileName(fileName)}': {exception.Message}"));
        }

        if (process is null)
        {
            return Result<int>.Failure(new Error(ErrorCode.ProcessStartFailed, $"'{Path.GetFileName(fileName)}' did not start."));
        }

        using (process)
        {
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                throw;
            }

            return Result<int>.Success(process.ExitCode);
        }
    }

    /// <inheritdoc />
    public Result StartDetached(IReadOnlyList<string> arguments, string workingDirectory) =>
        StartTenet(Environment.ProcessPath, arguments, workingDirectory);

    /// <summary>
    /// True when <paramref name="processPath"/> names tenet itself (DECISIONS P2-32 (h)): its file name without extension
    /// is <c>tenet</c>, ignoring case on Windows only.
    /// </summary>
    internal static bool IsTenet(string processPath) =>
        string.Equals(
            Path.GetFileNameWithoutExtension(processPath),
            "tenet",
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// Starts the running executable <paramref name="processPath"/> detached, only when it is tenet itself: under another
    /// host (<c>dotnet</c>) the arguments could resolve to a repository's own tools, so the start is refused (DECISIONS
    /// P2-32 (h)).
    /// </summary>
    internal Result StartTenet(string? processPath, IReadOnlyList<string> arguments, string workingDirectory)
    {
        if (processPath is null)
        {
            return Result.Failure(new Error(ErrorCode.ProcessStartFailed, "The path of the running tenet executable is not known, so nothing was started."));
        }

        return IsTenet(processPath)
            ? StartDetached(processPath, arguments, workingDirectory)
            : Result.Failure(new Error(
                ErrorCode.ProcessStartFailed,
                $"The running program '{Path.GetFileName(processPath)}' is not tenet, so tenet learn was not started in the background."));
    }

    /// <summary>
    /// Starts <paramref name="executable"/> detached (DECISIONS P2-32 (a)): the standard handles of this process are made
    /// non-inheritable first (nothing starts when that fails); the child's three streams are redirected and this side's
    /// ends closed at once, so the child holds none of the caller's pipes; no window. The <see cref="IDetachedTenetStarter"/>
    /// member passes <see cref="Environment.ProcessPath"/>; tests pass another program.
    /// </summary>
    internal Result StartDetached(string executable, IReadOnlyList<string> arguments, string workingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        var cleared = clearInheritance();
        if (!cleared.IsSuccess)
        {
            return cleared;
        }

        try
        {
            using var process = Process.Start(CreateDetachedStartInfo(executable, arguments, workingDirectory));
            if (process is null)
            {
                return Result.Failure(new Error(ErrorCode.ProcessStartFailed, $"'{Path.GetFileName(executable)}' did not start."));
            }

            // The child sees end of input, and its writes to closed pipes are dropped; disposing does not stop it.
            process.StandardInput.Close();
            process.StandardOutput.Close();
            process.StandardError.Close();
            return Result.Success();
        }
        catch (Win32Exception exception)
        {
            return Result.Failure(new Error(
                ErrorCode.ProcessStartFailed, $"Could not start '{Path.GetFileName(executable)}' in the background: {exception.Message}"));
        }
    }

    /// <summary>
    /// The start of a detached child: no shell, no window, all three streams redirected, in <paramref name="workingDirectory"/>,
    /// and without <see cref="GitHookVariables"/>.
    /// </summary>
    internal static ProcessStartInfo CreateDetachedStartInfo(string executable, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var name in GitHookVariables)
        {
            startInfo.Environment.Remove(name);
        }

        return startInfo;
    }

    /// <inheritdoc />
    public async Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        ArgumentNullException.ThrowIfNull(request.Arguments);
        using var process = new Process { StartInfo = CreateStartInfo(request) };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            return Result<ProcessOutput>.Failure(new Error(
                ErrorCode.ProcessStartFailed,
                $"Could not start '{request.FileName}': {exception.Message}"));
        }

        // Both pipes are drained before any input is written, so a child that answers while it reads cannot deadlock.
        // stdout past its limit stops the process at once (R-SEC-16); stderr is drained, and only its start is kept.
        var standardOutput = ReadBoundedAsync(process.StandardOutput.BaseStream, request.MaxOutputBytes, () => KillProcessTree(process));
        var standardError = ReadStartAsync(process.StandardError.BaseStream, MaxErrorBytes);
        try
        {
            await WriteStandardInputAsync(process, request.StandardInput, cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            // Too much stdout is answered at once: stderr is not waited for, since an orphaned grandchild may hold it
            // open; its read stays observed (finally).
            if (await standardOutput.WaitAsync(cancellationToken).ConfigureAwait(false) is not { } outputBytes)
            {
                return Result<ProcessOutput>.Failure(new Error(
                    ErrorCode.ProcessOutputTooLarge,
                    FormattableString.Invariant($"'{request.FileName}' wrote more than {request.MaxOutputBytes} bytes and was stopped.")));
            }

            return Result<ProcessOutput>.Success(new ProcessOutput(
                process.ExitCode,
                Utf8.GetString(outputBytes),
                await standardError.WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                StandardOutputBytes = outputBytes,
            });
        }
        catch (OperationCanceledException)
        {
            KillProcessTree(process);
            throw;
        }
        finally
        {
            // A read still running when RunAsync leaves early ends once the process is gone; a fault in it is observed
            // here, so no task is left unobserved.
            Observe(standardOutput);
            Observe(standardError);
        }
    }

    private static void Observe(Task task) =>
        _ = task.ContinueWith(
            static done => _ = done.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    // stdout is kept as bytes (git patch-id needs them unchanged) and decoded once for the text view. One byte past the
    // limit, `tooLarge` stops the process and null is returned; the reported length is never asked for.
    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, int maxBytes, Action tooLarge)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[ChunkBytes];
        int read;
        while ((read = await stream.ReadAsync(chunk, CancellationToken.None).ConfigureAwait(false)) > 0)
        {
            if (read > maxBytes - buffer.Length)
            {
                tooLarge();
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    // The first `keptBytes` of the stream as text; the rest is read and dropped, so the child never blocks on a full pipe.
    private static async Task<string> ReadStartAsync(Stream stream, int keptBytes)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[ChunkBytes];
        int read;
        while ((read = await stream.ReadAsync(chunk, CancellationToken.None).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, (int)Math.Min(read, keptBytes - buffer.Length));
        }

        return Utf8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    // The child never reads Tenet's own stdin (a hook payload): it gets the request's input or nothing, then end of file.
    private static async Task WriteStandardInputAsync(Process process, byte[]? input, CancellationToken cancellationToken)
    {
        try
        {
            if (input is not null)
            {
                // Written as bytes past the writer's buffer, so nothing is left to flush if the child stops reading.
                await process.StandardInput.BaseStream.WriteAsync(input, cancellationToken).ConfigureAwait(false);
                await process.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The child exited or closed its stdin before reading everything; its exit code and output still tell
            // the caller what happened.
        }
    }

    // Killing is best effort: the process may already have exited, or a descendant may be inaccessible. Either way the
    // caller must still see the cancellation, so TimeoutProcessRunner can report a timeout instead of a crash.
    private static void KillProcessTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            // Nothing left to stop that can be reached; the cancellation is rethrown by the caller.
        }
    }

    private static ProcessStartInfo CreateStartInfo(ProcessRequest request)
    {
        var startInfo = new ProcessStartInfo(request.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = request.WorkingDirectory ?? string.Empty,
        };
        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }
}
