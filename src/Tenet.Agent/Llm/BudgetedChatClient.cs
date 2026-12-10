using Microsoft.Extensions.AI;

namespace Tenet.Agent.Llm;

/// <summary>
/// Takes one call from the run's <see cref="LlmCallBudget"/> before each request, and sends none when it is used up
/// (R-LLM-6, R-PAT-7). Wraps <see cref="RetryingChatClient"/>, so transient retries count as one call (DECISIONS P2-19).
/// </summary>
internal sealed class BudgetedChatClient : DelegatingChatClient
{
    private readonly LlmCallBudget budget;

    public BudgetedChatClient(IChatClient inner, LlmCallBudget budget)
        : base(inner)
    {
        ArgumentNullException.ThrowIfNull(budget);
        this.budget = budget;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Take();
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Take();
        return base.GetStreamingResponseAsync(messages, options, cancellationToken);
    }

    private void Take()
    {
        if (!budget.TryTake())
        {
            throw new LlmBudgetExhaustedException();
        }
    }
}
