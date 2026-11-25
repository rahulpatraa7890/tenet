namespace Tenet.Core.Config;

/// <summary>The user config, outside every repository (SPEC.md §5.1). The only source of LLM settings (FR-19).</summary>
/// <param name="Llm">The LLM settings.</param>
public sealed record UserConfig(LlmConfig Llm);
