namespace Tenet.Core.Storage;

/// <summary>
/// The key of a cached LLM output (SPEC.md §9.1 item 2). Plain keys the store checks by format (SPEC.md §6): the call id
/// is a short identifier such as <c>C1</c>, the prompt version and the input hash are SHA-256 digests, and the model is
/// the name from the user config.
/// </summary>
/// <param name="CallId">The call id of SPEC.md §9.</param>
/// <param name="PromptVersion">The SHA-256 of the prompt file's bytes (DECISIONS P2-13).</param>
/// <param name="Model">The model the call was sent to.</param>
/// <param name="InputHash">The SHA-256 of the redacted input.</param>
public sealed record LlmResultKey(string CallId, string PromptVersion, string Model, string InputHash);
