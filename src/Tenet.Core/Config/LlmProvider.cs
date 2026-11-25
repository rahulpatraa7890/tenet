namespace Tenet.Core.Config;

/// <summary>The LLM provider named by <c>llm.provider</c> in the user config (SPEC.md §5.1).</summary>
public enum LlmProvider
{
    /// <summary><c>anthropic</c>: the Claude Messages API.</summary>
    Anthropic,

    /// <summary><c>openai</c>.</summary>
    OpenAi,

    /// <summary><c>azure-openai</c>.</summary>
    AzureOpenAi,

    /// <summary><c>google</c>: Gemini through its OpenAI-compatible endpoint.</summary>
    Google,

    /// <summary><c>ollama</c>: a local model.</summary>
    Ollama,

    /// <summary><c>openai-compatible</c>: any gateway that speaks the OpenAI chat API.</summary>
    OpenAiCompatible,

    /// <summary><c>none</c>: learning is off.</summary>
    None,
}
