using Tenet.Core.Llm;

namespace Tenet.Agent.Llm;

/// <summary>Backoff for transient retries: 2 seconds before the first, 4 before the second (DECISIONS P2-19).</summary>
public sealed class ExponentialRetryDelay : IRetryDelay
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    public Task WaitAsync(int retry, CancellationToken cancellationToken) =>
        Task.Delay(First * Math.Pow(2, retry - 1), cancellationToken);
}
