namespace Tenet.Agent.Llm;

/// <summary>
/// The Anthropic Messages API answered with an HTTP error. Thrown by <see cref="AnthropicChatClient"/>, as the OpenAI
/// client throws its own; <see cref="LlmFailure"/> reads the status of both.
/// </summary>
public sealed class LlmHttpException : Exception
{
    /// <summary>Creates the exception for <paramref name="statusCode"/>; <paramref name="providerMessage"/> is the provider's error text.</summary>
    public LlmHttpException(int statusCode, string providerMessage)
        : base(FormattableString.Invariant($"The LLM provider answered with HTTP {statusCode}."))
    {
        StatusCode = statusCode;
        ProviderMessage = providerMessage;
    }

    /// <summary>The HTTP status code.</summary>
    public int StatusCode { get; }

    /// <summary>The provider's error text, read only to recognise a rejected parameter; never logged or shown (R-ERR-5).</summary>
    public string ProviderMessage { get; }
}
