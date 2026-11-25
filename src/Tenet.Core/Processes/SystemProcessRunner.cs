using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// The real process runner; wired only in the composition root, always inside a <see cref="TimeoutProcessRunner"/> (R-PERF-4).
/// On cancellation it kills the process and every descendant it can still find. A background grandchild whose parent
/// has already exited is orphaned and cannot be found, so it is not killed; a Job Object or process group would be
/// needed for that and is out of scope.
/// </summary>
public sealed class SystemProcessRunner : IProcessRunner
{
    // Decodes stdout; invalid bytes become U+FFFD in the text view while StandardOutputBytes keeps them.
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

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
        var standardOutput = ReadAllBytesAsync(process.StandardOutput.BaseStream);
        var standardError = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await WriteStandardInputAsync(process, request.StandardInput, cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var outputBytes = await standardOutput.WaitAsync(cancellationToken).ConfigureAwait(false);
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
    }

    // stdout is kept as bytes (git patch-id needs them unchanged) and decoded once for the text view.
    private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, CancellationToken.None).ConfigureAwait(false);
        return buffer.ToArray();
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
        };
        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }
}
