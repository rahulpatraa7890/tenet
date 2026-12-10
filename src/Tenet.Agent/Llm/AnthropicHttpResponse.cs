namespace Tenet.Agent.Llm;

/// <summary>The status and the bounded body of one Anthropic Messages API response.</summary>
public sealed record AnthropicHttpResponse(int StatusCode, byte[] Body);
