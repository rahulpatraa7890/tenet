namespace Tenet.Agent.Llm;

/// <summary>The model tier of a call (SPEC.md §9): <c>llm.small_model</c> or <c>llm.strong_model</c>.</summary>
public enum LlmTier
{
    /// <summary>The small, fast model (C1, C2, C5).</summary>
    Small,

    /// <summary>The strong model (C3, C4, C6).</summary>
    Strong,
}
