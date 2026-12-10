using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.Extensions.AI;

using Tenet.Core.Llm;

namespace Tenet.Agent.Llm;

/// <summary>
/// Tenet's own <see cref="IChatClient"/> for the Anthropic Messages API (R-PAT-2; TECH_STACK; DECISIONS P2-26): it
/// builds the JSON with source generation and sends it through <see cref="IAnthropicTransport"/>. System messages are
/// the fixed part of the prompt and carry the cache breakpoint (SPEC.md §9.1 item 4). Tools and functions in the
/// options are never sent (R-SEC-13). <c>max_tokens</c> is required by the API, so the options must set it.
/// </summary>
internal sealed class AnthropicChatClient : IChatClient
{
    // The API version this adapter is written against; it changes only with the adapter.
    private const string ApiVersion = "2026-10-21";
    private const int Ok = 200;

    private static readonly FrozenDictionary<ReasoningEffort, string> Efforts = new Dictionary<ReasoningEffort, string>
    {
        [ReasoningEffort.Low] = "low",
        [ReasoningEffort.Medium] = "medium",
        [ReasoningEffort.High] = "high",
        [ReasoningEffort.ExtraHigh] = "xhigh",
    }.ToFrozenDictionary();

    private readonly IAnthropicTransport transport;
    private readonly Uri messagesUrl;
    private readonly string apiKey;
    private readonly string model;

    public AnthropicChatClient(IAnthropicTransport transport, Uri endpoint, string apiKey, string model)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(endpoint);

        this.transport = transport;
        var basePath = endpoint.AbsoluteUri.EndsWith('/') ? endpoint : new Uri(endpoint.AbsoluteUri + "/");
        messagesUrl = new Uri(basePath, "v1/messages");
        this.apiKey = apiKey;
        this.model = model;
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(BuildRequest(messages, options), AnthropicJsonContext.Default.Request);
        KeyValuePair<string, string>[] headers = [new("x-api-key", apiKey), new("anthropic-version", ApiVersion)];

        var response = await transport.PostAsync(messagesUrl, headers, body, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != Ok)
        {
            throw new LlmHttpException(response.StatusCode, ErrorMessage(response.Body));
        }

        return ToChatResponse(response.Body);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private AnthropicWire.Request BuildRequest(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var maxTokens = options?.MaxOutputTokens
            ?? throw new ArgumentException("The Anthropic Messages API needs MaxOutputTokens.", nameof(options));

        var all = messages.ToList();
        var system = all.Where(message => message.Role == ChatRole.System).Select(message => message.Text).ToList();
        var systemBlocks = system
            .Select((text, index) => new AnthropicWire.TextBlock(
                "text", text, index == system.Count - 1 ? new AnthropicWire.CacheControl("ephemeral") : null))
            .ToList();
        var conversation = all
            .Where(message => message.Role != ChatRole.System)
            .Select(message => new AnthropicWire.Message(Role(message.Role), [new AnthropicWire.TextBlock("text", message.Text, null)]))
            .ToList();
        var effort = options?.Reasoning?.Effort is { } level && Efforts.TryGetValue(level, out var name)
            ? new AnthropicWire.OutputConfig(name)
            : null;

        return new AnthropicWire.Request(model, maxTokens, systemBlocks, conversation, effort);
    }

    private static string Role(ChatRole role) =>
        role == ChatRole.User ? "user"
        : role == ChatRole.Assistant ? "assistant"
        : throw new ArgumentException($"Tenet sends only system, user and assistant messages, not '{role}'.", nameof(role));

    private static ChatResponse ToChatResponse(byte[] body)
    {
        AnthropicWire.Response? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(body, AnthropicJsonContext.Default.Response);
        }
        catch (JsonException)
        {
            // Not the documented shape: an empty answer, which fails validation like any other invalid output.
            return new ChatResponse();
        }

        var text = string.Concat((parsed?.Content ?? [])
            .Where(block => string.Equals(block.Type, "text", StringComparison.Ordinal))
            .Select(block => block.Text));
        var usage = parsed?.Usage;
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = parsed?.Model,
            Usage = new UsageDetails
            {
                InputTokenCount = usage?.InputTokens,
                OutputTokenCount = usage?.OutputTokens,
                CachedInputTokenCount = usage?.CacheReadInputTokens,
                AdditionalCounts = new AdditionalPropertiesDictionary<long>
                {
                    [LlmUsageKeys.CacheWriteInputTokens] = usage?.CacheCreationInputTokens ?? 0,
                },
            },
        };
    }

    private static string ErrorMessage(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize(body, AnthropicJsonContext.Default.ErrorBody)?.Error?.Message ?? string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
