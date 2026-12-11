namespace Tenet.Core.Storage;

/// <summary>One row of <c>llm_usage</c>: a call made or answered from the cache (SPEC.md §9.1 item 3).</summary>
/// <param name="CallId">The call id of SPEC.md §9.</param>
/// <param name="Model">The model the call was for.</param>
/// <param name="Tokens">The token counts the provider reported.</param>
/// <param name="LatencyMs">How long the call took, in milliseconds.</param>
/// <param name="Outcome">How the call ended.</param>
/// <param name="FromCache">True when the call was answered from the result cache with no request.</param>
/// <param name="At">When the call ended.</param>
public sealed record NewLlmUsage(
    string CallId,
    string Model,
    LlmTokenCounts Tokens,
    long LatencyMs,
    LlmCallOutcome Outcome,
    bool FromCache,
    DateTimeOffset At);
