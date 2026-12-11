using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Cli.Learn;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Learn;

/// <summary>
/// The scripted fake LLM of R-TEST-4 for <c>tenet learn</c>: each request takes the next scripted reply or exception,
/// after taking one call from the run's budget as the real budgeted client does. No request leaves the machine.
/// </summary>
internal sealed class ScriptedLearnLlm : ILearnLlm
{
    private readonly Queue<Func<ChatResponse>> steps = new();

    public int Requests { get; private set; }

    public bool Created { get; private set; }

    public Error? CreateFailure { get; set; }

    public ScriptedLearnLlm Reply(string text, long inputTokens = 0, long outputTokens = 0)
    {
        steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = new UsageDetails { InputTokenCount = inputTokens, OutputTokenCount = outputTokens },
        });
        return this;
    }

    public ScriptedLearnLlm Throw(Exception exception)
    {
        steps.Enqueue(() => throw exception);
        return this;
    }

    public Task<Result<LlmClients>> CreateAsync(LlmConfig config, LlmCallBudget budget, CancellationToken cancellationToken)
    {
        Created = true;
        if (CreateFailure is { } failure)
        {
            return Task.FromResult(Result<LlmClients>.Failure(failure));
        }

        var client = new Client(this, budget);
        return Task.FromResult(Result<LlmClients>.Success(
            new LlmClients(new LlmTierClient(config.SmallModel, client), new LlmTierClient(config.StrongModel, client), SendsEffort: false)));
    }

    private sealed class Client(ScriptedLearnLlm script, LlmCallBudget budget) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (!budget.TryTake())
            {
                throw new LlmBudgetExhaustedException();
            }

            script.Requests++;
            Assert.True(script.steps.Count > 0, "The scripted LLM was asked more often than the test expected.");
            return Task.FromResult(script.steps.Dequeue()());
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
