using Microsoft.Extensions.AI;

namespace Tenet.Agent.Llm;

/// <summary>
/// The client for <c>llm.provider: none</c> (R-PAT-10): it sends nothing and answers with an empty response, so callers
/// need no null checks. <c>tenet learn</c> reports that learning is off before it would ask (SPEC.md §9).
/// </summary>
public sealed class NoLlmChatClient : IChatClient
{
    /// <inheritdoc />
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse());

    /// <inheritdoc />
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        AsyncEnumerable.Empty<ChatResponseUpdate>();

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
