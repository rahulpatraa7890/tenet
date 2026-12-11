namespace Tenet.Core.Storage;

/// <summary>The token counts a provider reports for one call (SPEC.md §9.1 item 3).</summary>
/// <param name="Input">Input tokens.</param>
/// <param name="CacheRead">Input tokens read from the provider's prompt cache.</param>
/// <param name="CacheWrite">Input tokens written to the provider's prompt cache.</param>
/// <param name="Output">Output tokens.</param>
public sealed record LlmTokenCounts(long Input, long CacheRead, long CacheWrite, long Output)
{
    /// <summary>No tokens: a cache hit, or a call that reported none.</summary>
    public static LlmTokenCounts None { get; } = new(0, 0, 0, 0);
}
