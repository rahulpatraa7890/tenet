using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>Gives every process a time limit (R-PERF-4, R-PAT-7); running past it is an expected failure, <see cref="ErrorCode.Timeout"/>.</summary>
public sealed class TimeoutProcessRunner : IProcessRunner
{
    // CancelAfter accepts at most uint.MaxValue - 1 milliseconds (about 49.7 days).
    private static readonly TimeSpan MaximumTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly IProcessRunner inner;
    private readonly TimeSpan timeout;

    /// <summary>Wraps <paramref name="inner"/> with a limit that must be positive and at most about 49.7 days.</summary>
    public TimeoutProcessRunner(IProcessRunner inner, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeout, MaximumTimeout);
        this.inner = inner;
        this.timeout = timeout;
    }

    /// <inheritdoc />
    public async Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            return await inner.RunAsync(request, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The caller did not cancel, so the limit did; the inner runner has already killed the process.
            return Result<ProcessOutput>.Failure(new Error(
                ErrorCode.Timeout,
                FormattableString.Invariant($"'{request.FileName}' did not finish within {timeout.TotalMilliseconds} ms.")));
        }
    }
}
