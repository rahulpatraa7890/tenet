namespace Tenet.Agent.Llm;

/// <summary>Keys of <c>UsageDetails.AdditionalCounts</c> that Tenet's own adapter sets (SPEC.md §9.1 item 3).</summary>
public static class LlmUsageKeys
{
    /// <summary>Input tokens written to the provider's prompt cache (Anthropic's <c>cache_creation_input_tokens</c>).</summary>
    public const string CacheWriteInputTokens = "CacheWriteInputTokens";
}
