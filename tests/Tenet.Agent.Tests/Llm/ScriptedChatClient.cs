using Microsoft.Extensions.AI;

namespace Tenet.Agent.Tests.Llm;

/// <summary>
/// The scripted fake <see cref="IChatClient"/> of R-TEST-4: each request takes the next scripted step, a reply text or
/// an exception, and is recorded with its messages and options. A request past the script fails the test.
/// </summary>
internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<ChatResponse>> steps = new();

    public List<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Requests { get; } = [];

    public ScriptedChatClient Reply(string text, UsageDetails? usage = null)
    {
        steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = usage });
        return this;
    }

    public ScriptedChatClient Throw(Exception exception)
    {
        steps.Enqueue(() => throw exception);
        return this;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add(([.. messages], options));
        Assert.True(steps.Count > 0, "The scripted LLM was asked more often than the test expected.");
        return Task.FromResult(steps.Dequeue()());
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
