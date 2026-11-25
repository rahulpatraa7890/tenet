using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>Runs an external process (git, ast-grep) from an argument list; the only way code starts one (R-ARCH-4, R-AOT-5).</summary>
public interface IProcessRunner
{
    /// <summary>Runs the process to completion; a non-zero exit code is a success that carries the code. Cancellation kills the process and its children and throws.</summary>
    Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken);
}
