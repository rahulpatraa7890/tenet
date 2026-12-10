using System.Text.Json.Serialization;

namespace Tenet.Agent.Llm;

/// <summary>
/// The JSON shapes of the Anthropic Messages API that Tenet sends and reads, serialised by source generation
/// (R-AOT-3). The request has no field for tools or functions, so none can be offered (R-SEC-13, FR-19).
/// </summary>
internal static class AnthropicWire
{
    public sealed record Request(
        string Model,
        int MaxTokens,
        IReadOnlyList<TextBlock> System,
        IReadOnlyList<Message> Messages,
        OutputConfig? OutputConfig);

    public sealed record TextBlock(string Type, string Text, CacheControl? CacheControl);

    public sealed record CacheControl(string Type);

    public sealed record Message(string Role, IReadOnlyList<TextBlock> Content);

    public sealed record OutputConfig(string Effort);

    public sealed record Response(IReadOnlyList<ContentBlock>? Content, Usage? Usage, string? StopReason, string? Model);

    public sealed record ContentBlock(string? Type, string? Text);

    public sealed record Usage(long? InputTokens, long? OutputTokens, long? CacheCreationInputTokens, long? CacheReadInputTokens);

    public sealed record ErrorBody(ErrorDetail? Error);

    public sealed record ErrorDetail(string? Type, string? Message);
}

/// <summary>Source-generated JSON for <see cref="AnthropicWire"/>: snake_case names, nulls left out (R-AOT-3).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AnthropicWire.Request))]
[JsonSerializable(typeof(AnthropicWire.Response))]
[JsonSerializable(typeof(AnthropicWire.ErrorBody))]
internal sealed partial class AnthropicJsonContext : JsonSerializerContext;
