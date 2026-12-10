namespace Tenet.Agent.Llm;

/// <summary>
/// Sends one request to the Anthropic Messages API and reads its response with the 1 MiB limit (DECISIONS P2-25,
/// P2-26). Implemented only by <see cref="LlmHttpClientFactory"/>, the one owner of <c>HttpClient</c> (R-ARCH-4).
/// </summary>
public interface IAnthropicTransport
{
    /// <summary>
    /// Posts <paramref name="jsonBody"/> to <paramref name="url"/> with <paramref name="headers"/>; throws
    /// <see cref="LlmResponseTooLargeException"/> for a body over the limit.
    /// </summary>
    Task<AnthropicHttpResponse> PostAsync(
        Uri url, IReadOnlyList<KeyValuePair<string, string>> headers, byte[] jsonBody, CancellationToken cancellationToken);
}
