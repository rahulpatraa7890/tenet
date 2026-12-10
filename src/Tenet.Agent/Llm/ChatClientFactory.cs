using System.Collections.Frozen;
using Microsoft.Extensions.AI;
using Tenet.Core.Llm;
using Tenet.Core.Config;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Agent.Llm;

/// <summary>
/// Picks the client for <c>llm.provider</c> (R-PAT-3; SPEC.md §5.1; DECISIONS P2-10): <c>anthropic</c> through
/// Tenet's own adapter, every other provider through the one OpenAI client, <c>none</c> through
/// <see cref="NoLlmChatClient"/>. Each tier's client is budgeted and retried (R-PAT-7). Provider, endpoint, models and
/// key variable come only from the user config; the key only from the environment (FR-19, R-SEC-2, R-SEC-9).
/// </summary>
public sealed class ChatClientFactory
{
    // Ollama's local /v1 endpoint ignores the key, but the OpenAI client needs a non-empty one.
    private const string OllamaPlaceholderKey = "ollama";

    private static readonly FrozenDictionary<LlmProvider, ProviderProfile> Profiles = new Dictionary<LlmProvider, ProviderProfile>
    {
        [LlmProvider.Anthropic] = new(new Uri("https://api.anthropic.com/"), "ANTHROPIC_API_KEY", KeyNeeded: true, SendsEffort: true, UsesAnthropicApi: true),
        [LlmProvider.OpenAi] = new(new Uri("https://api.openai.com/v1"), "OPENAI_API_KEY", KeyNeeded: true, SendsEffort: true, UsesAnthropicApi: false),
        [LlmProvider.AzureOpenAi] = new(null, "AZURE_OPENAI_API_KEY", KeyNeeded: true, SendsEffort: false, UsesAnthropicApi: false),
        [LlmProvider.Google] = new(new Uri("https://generativelanguage.googleapis.com/v1beta/openai/"), "GEMINI_API_KEY", KeyNeeded: true, SendsEffort: false, UsesAnthropicApi: false),
        [LlmProvider.Ollama] = new(new Uri("http://localhost:11434/v1"), null, KeyNeeded: false, SendsEffort: false, UsesAnthropicApi: false),
        [LlmProvider.OpenAiCompatible] = new(null, null, KeyNeeded: true, SendsEffort: false, UsesAnthropicApi: false),
    }.ToFrozenDictionary();

    private readonly IEnvironmentVariables environment;
    private readonly IOpenAiChatClientFactory openAi;
    private readonly IAnthropicTransport anthropic;
    private readonly IRetryDelay retryDelay;

    /// <summary>Creates a factory over the two transports of <see cref="LlmHttpClientFactory"/>.</summary>
    public ChatClientFactory(
        IEnvironmentVariables environment, IOpenAiChatClientFactory openAi, IAnthropicTransport anthropic, IRetryDelay retryDelay)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(openAi);
        ArgumentNullException.ThrowIfNull(anthropic);
        ArgumentNullException.ThrowIfNull(retryDelay);

        this.environment = environment;
        this.openAi = openAi;
        this.anthropic = anthropic;
        this.retryDelay = retryDelay;
    }

    /// <summary>The clients of both tiers, each taking from <paramref name="budget"/>; ConfigInvalid without an endpoint or key.</summary>
    public Result<LlmClients> Create(LlmConfig config, LlmCallBudget budget)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(budget);

        if (!Profiles.TryGetValue(config.Provider, out var profile))
        {
            var none = new NoLlmChatClient();
            return Result<LlmClients>.Success(new LlmClients(new(config.SmallModel, none), new(config.StrongModel, none), SendsEffort: false));
        }

        if ((config.BaseUrl ?? profile.DefaultEndpoint) is not { } endpoint)
        {
            return Invalid("'llm.base_url' is required for this provider (SPEC.md §5.1).");
        }

        var variable = config.ApiKeyEnv.Length > 0 ? config.ApiKeyEnv : profile.KeyVariable;
        if (variable is null && profile.KeyNeeded)
        {
            // openai-compatible has no default variable, so no other provider's key reaches a gateway (DECISIONS P2-27).
            return Invalid("'llm.api_key_env' is required for this provider (SPEC.md §5.1).");
        }

        var key = variable is null ? OllamaPlaceholderKey : environment.Get(variable);
        if (string.IsNullOrWhiteSpace(key))
        {
            return Invalid($"No API key: set the environment variable {variable}. Keys are read only from the environment (SPEC.md §5.1).");
        }

        return Result<LlmClients>.Success(new LlmClients(
            Tier(profile, endpoint, key, config.SmallModel, budget),
            Tier(profile, endpoint, key, config.StrongModel, budget),
            profile.SendsEffort));
    }

    private LlmTierClient Tier(ProviderProfile profile, Uri endpoint, string key, string model, LlmCallBudget budget)
    {
        var provider = profile.UsesAnthropicApi
            ? new AnthropicChatClient(anthropic, endpoint, key, model)
            : openAi.Create(endpoint, key, model);
        return new LlmTierClient(model, new BudgetedChatClient(new RetryingChatClient(provider, retryDelay), budget));
    }

    private static Result<LlmClients> Invalid(string message) => Result<LlmClients>.Failure(new Error(ErrorCode.ConfigInvalid, message));

    private sealed record ProviderProfile(Uri? DefaultEndpoint, string? KeyVariable, bool KeyNeeded, bool SendsEffort, bool UsesAnthropicApi);
}
