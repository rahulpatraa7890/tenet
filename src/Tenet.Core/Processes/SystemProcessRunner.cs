using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>The real process runner; wired only in the composition root, always inside a <see cref="TimeoutProcessRunner"/> (R-PERF-4).</summary>
public sealed class SystemProcessRunner : IProcessRunner
{
    /// <inheritdoc />
    public async Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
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

        // Closed at once: the child must never read Tenet's own stdin (a hook payload) or wait for input.
        process.StandardInput.Close();
        var standardOutput = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var standardError = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return Result<ProcessOutput>.Success(new ProcessOutput(
                process.ExitCode,
                await standardOutput.WaitAsync(cancellationToken).ConfigureAwait(false),
                await standardError.WaitAsync(cancellationToken).ConfigureAwait(false)));
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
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
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }
}
