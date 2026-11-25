namespace Tenet.Core.Config;

/// <summary>
/// The <c>llm</c> section of the user config (SPEC.md §5.1). It names the environment variable that holds the API
/// key, never the key itself (R-SEC-2).
/// </summary>
/// <param name="Provider">Which provider to call.</param>
/// <param name="SmallModel">Model for the small-tier calls; empty only when the provider is <see cref="LlmProvider.None"/>.</param>
/// <param name="StrongModel">Model for the strong-tier calls; empty only when the provider is <see cref="LlmProvider.None"/>.</param>
/// <param name="BaseUrl">Endpoint override; required for <see cref="LlmProvider.OpenAiCompatible"/>, otherwise optional.</param>
/// <param name="ApiKeyEnv">Name of the environment variable that holds the key; empty means the provider's default variable.</param>
/// <param name="CallBudget">LLM calls allowed per <c>tenet learn</c> run.</param>
public sealed record LlmConfig(
    LlmProvider Provider,
    string SmallModel,
    string StrongModel,
    Uri? BaseUrl,
    string ApiKeyEnv,
    int CallBudget);
