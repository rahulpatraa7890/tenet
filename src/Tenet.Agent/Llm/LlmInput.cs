namespace Tenet.Agent.Llm;

/// <summary>
/// The data of one call (SPEC.md §9.1 item 4): the slowly changing sections first (C2's cluster statements), then the
/// per-item sections. Each list is in the order the caller states (R-CODE-12).
/// </summary>
public sealed record LlmInput(IReadOnlyList<PromptSection> Stable, IReadOnlyList<PromptSection> Item);
