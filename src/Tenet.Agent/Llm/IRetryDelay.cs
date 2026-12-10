namespace Tenet.Agent.Llm;

/// <summary>The wait before a transient retry (DECISIONS P2-19); injected, so tests do not wait.</summary>
public interface IRetryDelay
{
    /// <summary>Waits before retry number <paramref name="retry"/> (1 or 2).</summary>
    Task WaitAsync(int retry, CancellationToken cancellationToken);
}
