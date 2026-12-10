namespace Tenet.Agent.Llm;

/// <summary>The clients of both tiers for one run, and whether the provider is sent effort (SPEC.md §9.1 item 5).</summary>
/// <param name="Small">The small tier.</param>
/// <param name="Strong">The strong tier.</param>
/// <param name="SendsEffort">True for <c>anthropic</c> and <c>openai</c> only (DECISIONS P2-18).</param>
public sealed record LlmClients(LlmTierClient Small, LlmTierClient Strong, bool SendsEffort)
{
    /// <summary>The client of <paramref name="tier"/>.</summary>
    public LlmTierClient For(LlmTier tier) => tier == LlmTier.Small ? Small : Strong;
}
