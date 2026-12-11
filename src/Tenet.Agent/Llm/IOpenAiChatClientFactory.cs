using Microsoft.Extensions.AI;

namespace Tenet.Agent.Llm;

/// <summary>
/// Builds the one OpenAI client (DECISIONS P2-10) for an endpoint, key and model, on Tenet's own HTTP transport
/// (proxy, certificate authorities, response limit). Implemented only by <see cref="LlmHttpClientFactory"/>.
/// </summary>
public interface IOpenAiChatClientFactory
{
    /// <summary>An <see cref="IChatClient"/> for <paramref name="model"/> at <paramref name="endpoint"/>; the OpenAI SDK's own retries are off.</summary>
    IChatClient Create(Uri endpoint, string apiKey, string model);
}
