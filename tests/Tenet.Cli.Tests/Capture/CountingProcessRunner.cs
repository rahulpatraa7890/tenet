using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Capture;

/// <summary>Runs every process through <paramref name="inner"/> and counts them (thread-safe).</summary>
internal sealed class CountingProcessRunner(IProcessRunner inner) : IProcessRunner
{
    private int count;

    /// <summary>How many processes were started so far.</summary>
    public int Count => Volatile.Read(ref count);

    public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref count);
        return inner.RunAsync(request, cancellationToken);
    }
}
