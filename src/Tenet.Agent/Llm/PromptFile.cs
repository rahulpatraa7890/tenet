namespace Tenet.Agent.Llm;

/// <summary>One embedded prompt file (R-LLM-3) and its version, the SHA-256 of its bytes (DECISIONS P2-13).</summary>
/// <param name="CallId">The call id of SPEC.md §9 the prompt belongs to.</param>
/// <param name="Text">The fixed instructions and output schema: the stable prefix of SPEC.md §9.1 item 4.</param>
/// <param name="Version">64 lowercase hex digits.</param>
public sealed record PromptFile(string CallId, string Text, string Version);
