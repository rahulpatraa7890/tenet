using System.ClientModel;
using Microsoft.Extensions.AI;

namespace Tenet.Agent.Llm;

/// <summary>
/// Wraps the OpenAI client (DECISIONS P2-10) so a 200 reply of the wrong shape is an invalid output, as in
/// <see cref="AnthropicChatClient"/>: JSON such as <c>{}</c>, <c>null</c> or <c>{"choices":"x"}</c> makes the OpenAI SDK
/// throw argument or operation exceptions, which become an empty answer here. Failures about HTTP, I/O, the size limit
/// or cancellation pass through unchanged for <see cref="LlmCallRunner"/> and <see cref="RetryingChatClient"/>
/// (R-PAT-7; T2.5 re-review).
/// </summary>
internal sealed class OpenAiReplyShapeGuard(IChatClient inner) : DelegatingChatClient(inner)
{
    /// <inheritdoc />
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!IsAboutTheTransport(exception))
        {
            return new ChatResponse();
        }
    }

    private static bool IsAboutTheTransport(Exception exception) =>
        exception is ClientResultException or HttpRequestException or IOException or OperationCanceledException
            or TimeoutException or LlmResponseTooLargeException;
}
