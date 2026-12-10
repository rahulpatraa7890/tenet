using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Core.Llm;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Llm;

// SPEC.md §5.1 (R-PAT-3): every provider, its endpoint and its key variable; keys only from the environment.
public sealed class ChatClientFactoryTests
{
    private sealed class RecordingOpenAi : IOpenAiChatClientFactory
    {
        public List<(Uri Endpoint, string Key, string Model)> Created { get; } = [];

        public IChatClient Create(Uri endpoint, string apiKey, string model)
        {
            Created.Add((endpoint, apiKey, model));
            return new ScriptedChatClient();
        }
    }

    private sealed class NoTransport : IAnthropicTransport
    {
        public Task<AnthropicHttpResponse> PostAsync(
            Uri url, IReadOnlyList<KeyValuePair<string, string>> headers, byte[] jsonBody, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No request is sent in these tests.");
    }

    private static LlmConfig Config(LlmProvider provider, string? baseUrl = null, string apiKeyEnv = "") =>
        new(provider, "small-m", "strong-m", baseUrl is null ? null : new Uri(baseUrl), apiKeyEnv, 50);

    private static (Result<LlmClients> Result, RecordingOpenAi OpenAi) Create(LlmConfig config, Dictionary<string, string> environment)
    {
        var openAi = new RecordingOpenAi();
        var factory = new ChatClientFactory(new FakeEnvironment(environment), openAi, new NoTransport(), new ExponentialRetryDelay());
        return (factory.Create(config, new LlmCallBudget(5)), openAi);
    }

    [Theory]
    [InlineData(LlmProvider.OpenAi, null, "OPENAI_API_KEY", "https://api.openai.com/v1")]
    [InlineData(LlmProvider.Google, null, "GEMINI_API_KEY", "https://generativelanguage.googleapis.com/v1beta/openai/")]
    [InlineData(LlmProvider.AzureOpenAi, "https://r.openai.azure.com/openai/v1/", "AZURE_OPENAI_API_KEY", "https://r.openai.azure.com/openai/v1/")]
    [InlineData(LlmProvider.OpenAiCompatible, "https://gateway.example/v1", "GATEWAY_KEY", "https://gateway.example/v1")]
    [InlineData(LlmProvider.OpenAi, "https://gateway.example/v1", "OPENAI_API_KEY", "https://gateway.example/v1")]
    public void OpenAiCompatibleProviders_UseTheOneOpenAiClient(LlmProvider provider, string? baseUrl, string keyVariable, string endpoint)
    {
        var apiKeyEnv = provider == LlmProvider.OpenAiCompatible ? keyVariable : "";
        var (result, openAi) = Create(Config(provider, baseUrl, apiKeyEnv), new() { [keyVariable] = "key-1" });

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [(new Uri(endpoint), "key-1", "small-m"), (new Uri(endpoint), "key-1", "strong-m")],
            openAi.Created);
        Assert.Equal(("small-m", "strong-m"), (result.Value.Small.Model, result.Value.Strong.Model));
    }

    // Ollama needs no key: its local /v1 endpoint ignores it.
    [Fact]
    public void Ollama_UsesTheLocalEndpoint_WithNoKeyNeeded()
    {
        var (result, openAi) = Create(Config(LlmProvider.Ollama), []);

        Assert.True(result.IsSuccess);
        Assert.Equal(new Uri("http://localhost:11434/v1"), openAi.Created[0].Endpoint);
    }

    [Fact]
    public void Anthropic_UsesTenetsOwnAdapter()
    {
        var (result, openAi) = Create(Config(LlmProvider.Anthropic), new() { ["ANTHROPIC_API_KEY"] = "key-1" });

        Assert.True(result.IsSuccess);
        Assert.Empty(openAi.Created);
        Assert.NotNull(result.Value.Small.Client.GetService<AnthropicChatClient>());
    }

    // SPEC.md §5.1: api_key_env names the variable; the default is not read then.
    [Fact]
    public void ApiKeyEnv_NamesTheVariable()
    {
        var (result, openAi) = Create(Config(LlmProvider.OpenAi, apiKeyEnv: "MY_GATEWAY_KEY"), new() { ["MY_GATEWAY_KEY"] = "mine", ["OPENAI_API_KEY"] = "default" });

        Assert.True(result.IsSuccess);
        Assert.Equal("mine", openAi.Created[0].Key);
    }

    [Theory]
    [InlineData(LlmProvider.Anthropic, "", "ANTHROPIC_API_KEY")]
    [InlineData(LlmProvider.OpenAi, "", "OPENAI_API_KEY")]
    [InlineData(LlmProvider.OpenAi, "MY_GATEWAY_KEY", "MY_GATEWAY_KEY")]
    [InlineData(LlmProvider.Ollama, "MY_OLLAMA_KEY", "MY_OLLAMA_KEY")]
    public void AMissingKey_IsAConfigError_NamingTheVariable(LlmProvider provider, string apiKeyEnv, string variable)
    {
        var (result, _) = Create(Config(provider, apiKeyEnv: apiKeyEnv), new() { ["OTHER"] = "x" });

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains(variable, result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LlmProvider.AzureOpenAi)]
    [InlineData(LlmProvider.OpenAiCompatible)]
    public void ProvidersWithoutADefaultEndpoint_NeedABaseUrl(LlmProvider provider)
    {
        var (result, _) = Create(Config(provider, apiKeyEnv: "GATEWAY_KEY"), new() { ["GATEWAY_KEY"] = "k" });

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }

    // DECISIONS P2-27: openai-compatible has no default key variable; OPENAI_API_KEY is never sent to a gateway.
    [Fact]
    public void OpenAiCompatible_WithoutApiKeyEnv_IsAConfigError()
    {
        var (result, openAi) = Create(Config(LlmProvider.OpenAiCompatible, "https://gateway.example/v1"), new() { ["OPENAI_API_KEY"] = "k" });

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("llm.api_key_env", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(openAi.Created);
    }

    [Fact]
    public void ProviderNone_GivesTheNullObject_AndReadsNoKey()
    {
        var (result, openAi) = Create(Config(LlmProvider.None) with { SmallModel = "", StrongModel = "" }, []);

        Assert.True(result.IsSuccess);
        Assert.IsType<NoLlmChatClient>(result.Value.Small.Client);
        Assert.Empty(openAi.Created);
    }

    // SPEC.md §9.1 item 5: effort only for anthropic and openai.
    [Theory]
    [InlineData(LlmProvider.Anthropic, true)]
    [InlineData(LlmProvider.OpenAi, true)]
    [InlineData(LlmProvider.AzureOpenAi, false)]
    [InlineData(LlmProvider.Google, false)]
    [InlineData(LlmProvider.Ollama, false)]
    [InlineData(LlmProvider.OpenAiCompatible, false)]
    public void Effort_IsSentOnlyForAnthropicAndOpenAi(LlmProvider provider, bool sendsEffort)
    {
        var environment = new Dictionary<string, string>
        {
            ["ANTHROPIC_API_KEY"] = "k", ["OPENAI_API_KEY"] = "k", ["AZURE_OPENAI_API_KEY"] = "k", ["GEMINI_API_KEY"] = "k", ["GATEWAY_KEY"] = "k",
        };

        var apiKeyEnv = provider == LlmProvider.OpenAiCompatible ? "GATEWAY_KEY" : "";
        var (result, _) = Create(Config(provider, "https://gateway.example/v1", apiKeyEnv), environment);

        Assert.Equal(sendsEffort, result.Value.SendsEffort);
    }

    // Every tier client is budgeted and retried (R-PAT-7): the outermost decorator is the budget.
    [Fact]
    public void TierClients_AreBudgetedAndRetried()
    {
        var (result, _) = Create(Config(LlmProvider.OpenAi), new() { ["OPENAI_API_KEY"] = "k" });

        Assert.IsType<BudgetedChatClient>(result.Value.Small.Client);
        Assert.NotNull(result.Value.Small.Client.GetService<RetryingChatClient>());
    }

    // RULES R-SOLID-D (DECISIONS P2-27): abstractions live in Tenet.Core unless their signatures use IChatClient.
    [Fact]
    public void RSolidD_TheTransportAndRetryAbstractions_LiveInCore_TheClientFactoryInAgent()
    {
        Assert.Equal("Tenet.Core", typeof(IAnthropicTransport).Assembly.GetName().Name);
        Assert.Equal("Tenet.Core", typeof(IRetryDelay).Assembly.GetName().Name);
        Assert.Equal("Tenet.Core", typeof(AnthropicHttpResponse).Assembly.GetName().Name);
        Assert.Equal("Tenet.Agent", typeof(IOpenAiChatClientFactory).Assembly.GetName().Name);
    }
}
