using Microsoft.Extensions.AI;

using Tenet.Core.Llm;

namespace Tenet.Agent.Llm;

/// <summary>
/// Retries a transient HTTP failure (429, 5xx) at most twice with backoff, and a request whose effort the model
/// rejected once without it, remembering that for the rest of the run (R-PAT-7; SPEC.md §9.1 item 5; DECISIONS P2-18,
/// P2-19). Everything it sends is one call. One instance per tier and run, so the memory is per model.
/// </summary>
internal sealed class RetryingChatClient : DelegatingChatClient
{
    private readonly IRetryDelay delay;
    private volatile bool effortRejected;

    public RetryingChatClient(IChatClient inner, IRetryDelay delay)
        : base(inner)
    {
        ArgumentNullException.ThrowIfNull(delay);
        this.delay = delay;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = effortRejected ? WithoutEffort(options) : options;
        var transientRetries = 0;
        while (true)
        {
            try
            {
                return await base.GetResponseAsync(messages, request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (request?.Reasoning is not null && LlmFailure.IsEffortRejected(exception))
            {
                effortRejected = true;
                request = WithoutEffort(request);
            }
            catch (Exception exception) when (transientRetries < LlmLimits.MaxTransientRetries && LlmFailure.IsTransient(exception))
            {
                transientRetries++;
                await delay.WaitAsync(transientRetries, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static ChatOptions? WithoutEffort(ChatOptions? options)
    {
        if (options?.Reasoning is null)
        {
            return options;
        }

        var copy = options.Clone();
        copy.Reasoning = null;
        return copy;
    }
}
