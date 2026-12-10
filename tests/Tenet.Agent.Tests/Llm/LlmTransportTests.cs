using System.Text;
using System.Text.Json;
using Tenet.Agent.Llm;
using Tenet.Core.Llm;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Llm;

// The real HTTP stack of LlmHttpClientFactory (DECISIONS P2-25, P2-26) against a server on the loopback interface:
// what each provider's request holds, the response size limit, the time limit and redirects.
public sealed class LlmTransportTests : IAsyncLifetime
{
    private const string Valid = "{\"IsCorrection\":true,\"RuleStatement\":\"Use the repository\",\"Confidence\":0.9}";
    private const string Key = "test-key-1";

    private static readonly string[] ToolKeys = ["tools", "tool_choice", "functions", "function_call", "parallel_tool_calls"];

    private static readonly LlmCall<TestOutput> Call = new(
        "T1", LlmTier.Small, 256, Microsoft.Extensions.AI.ReasoningEffort.Low, TestOutputJsonContext.Default.TestOutput, _ => true);

    private AgentTestDatabase database = null!;

    public async ValueTask InitializeAsync() => database = await AgentTestDatabase.CreateAsync();

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    internal static string OpenAiReply(string content) =>
        "{\"id\":\"c1\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\""
        + JsonEncodedText.Encode(content) + "\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"total_tokens\":15,\"prompt_tokens_details\":{\"cached_tokens\":4}}}";

    internal static string AnthropicReply(string content) =>
        "{\"id\":\"m1\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"m\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"x\"},{\"type\":\"text\",\"text\":\""
        + JsonEncodedText.Encode(content) + "\"}],\"stop_reason\":\"end_turn\",\"usage\":{\"input_tokens\":10,\"output_tokens\":5,\"cache_creation_input_tokens\":7,\"cache_read_input_tokens\":3}}";

    internal static async Task<(LlmCallRunner Runner, LlmHttpClientFactory Http)> StackAsync(
        AgentTestDatabase database, LlmProvider provider, Uri baseUrl, Dictionary<string, string> environment, TimeSpan? timeout = null)
    {
        var fake = new FakeEnvironment(environment);
        var settings = await new LlmNetworkSettingsReader(fake).ReadAsync(timeout ?? TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.True(settings.IsSuccess);
        var http = new LlmHttpClientFactory(settings.Value);
        var config = new LlmConfig(provider, "small-model", "strong-model", baseUrl, provider == LlmProvider.OpenAiCompatible ? "OPENAI_API_KEY" : "", 10);
        var clients = new ChatClientFactory(fake, http, http, new NoRetryDelay()).Create(config, new LlmCallBudget(10));
        Assert.True(clients.IsSuccess);
        return (new LlmCallRunner(clients.Value, PromptLoaderTests.TestPrompts, database.Results, database.Usage, database.Redactor, database.Clock), http);
    }

    private LlmInput Input => new([], [new PromptSection("message", database.Redactor.Redact("no, call the repository"))]);

    private static void AssertNoToolKeys(string body)
    {
        using var document = JsonDocument.Parse(body);
        var names = new List<string>();
        Collect(document.RootElement, names);
        Assert.Empty(names.Intersect(ToolKeys, StringComparer.Ordinal));
    }

    private static void Collect(JsonElement element, List<string> names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                names.Add(property.Name);
                Collect(property.Value, names);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                Collect(item, names);
            }
        }
    }

    // FR-19, R-SEC-13: the OpenAI client's request offers no tools; the key goes only in the Authorization header.
    [Fact]
    public async Task FR19_OpenAiRequest_OffersNoTools()
    {
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(200, OpenAiReply(Valid)));
        var (runner, http) = await StackAsync(database, LlmProvider.OpenAiCompatible, new Uri($"http://127.0.0.1:{server.Port}/v1"), new() { ["OPENAI_API_KEY"] = Key });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.True(result.IsSuccess);
        var request = Assert.Single(server.Requests);
        Assert.Equal("POST /v1/chat/completions HTTP/1.1", request.RequestLine);
        Assert.Equal("Bearer " + Key, request.Headers["Authorization"]);
        AssertNoToolKeys(request.Body);
        Assert.DoesNotContain(Key, request.Body, StringComparison.Ordinal);
        Assert.Equal(["10|4|0|5"], await database.RowsAsync("SELECT input_tokens || '|' || cache_read_tokens || '|' || cache_write_tokens || '|' || output_tokens FROM llm_usage;"));
    }

    // FR-19, SPEC.md §9.1 items 4 and 5: the Anthropic request offers no tools, puts the cache breakpoint on the fixed
    // prompt, sends effort, and its usage counts are recorded by kind.
    [Fact]
    public async Task FR19_AnthropicRequest_OffersNoTools_AndCarriesTheCacheBreakpoint()
    {
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(200, AnthropicReply(Valid)));
        var (runner, http) = await StackAsync(database, LlmProvider.Anthropic, new Uri($"http://127.0.0.1:{server.Port}"), new() { ["ANTHROPIC_API_KEY"] = Key });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.True(result.IsSuccess);
        var request = Assert.Single(server.Requests);
        Assert.Equal("POST /v1/messages HTTP/1.1", request.RequestLine);
        Assert.Equal(Key, request.Headers["x-api-key"]);
        Assert.Equal("2026-10-21", request.Headers["anthropic-version"]);
        AssertNoToolKeys(request.Body);
        using var body = JsonDocument.Parse(request.Body);
        var root = body.RootElement;
        Assert.Equal("small-model", root.GetProperty("model").GetString());
        Assert.Equal(256, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal("ephemeral", root.GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal(PromptLoaderTests.TestPrompts.Load("T1").Text, root.GetProperty("system")[0].GetProperty("text").GetString());
        Assert.Equal("user", root.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Equal("low", root.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal(["10|3|7|5"], await database.RowsAsync("SELECT input_tokens || '|' || cache_read_tokens || '|' || cache_write_tokens || '|' || output_tokens FROM llm_usage;"));
    }

    // R-SEC-16, DECISIONS P2-25: a body just over 1 MiB is not read past the limit and is an invalid output.
    [Theory]
    [InlineData(LlmProvider.Anthropic)]
    [InlineData(LlmProvider.OpenAiCompatible)]
    public async Task AResponseBodyJustOverOneMebibyte_IsAnInvalidOutput(LlmProvider provider)
    {
        var tooLarge = new byte[LlmLimits.MaxResponseBytes + 1];
        Array.Fill(tooLarge, (byte)' ');
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(200, tooLarge));
        var (runner, http) = await StackAsync(database, provider, new Uri($"http://127.0.0.1:{server.Port}/v1"), new() { ["ANTHROPIC_API_KEY"] = Key, ["OPENAI_API_KEY"] = Key });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.Equal(ErrorCode.LlmRefused, result.Error.Code);
        Assert.Equal(["invalid", "invalid", "invalid"], await database.RowsAsync("SELECT outcome FROM llm_usage ORDER BY id;"));
    }

    // R-PERF-4: a server that never answers ends the call at its time limit.
    [Theory]
    [InlineData(LlmProvider.Anthropic)]
    [InlineData(LlmProvider.OpenAiCompatible)]
    public async Task AServerThatNeverAnswers_IsATimeout(LlmProvider provider)
    {
        await using var server = new LocalHttpServer(_ => null);
        var (runner, http) = await StackAsync(
            database, provider, new Uri($"http://127.0.0.1:{server.Port}/v1"), new() { ["ANTHROPIC_API_KEY"] = Key, ["OPENAI_API_KEY"] = Key }, TimeSpan.FromMilliseconds(500));
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
    }

    // A redirect could carry the key header to another host, so none is followed.
    [Fact]
    public async Task ARedirect_IsNotFollowed()
    {
        await using var elsewhere = new LocalHttpServer(_ => LocalHttpServer.Response(200, AnthropicReply(Valid)));
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(
            307, [], extraHeaders: $"Location: http://127.0.0.1:{elsewhere.Port}/v1/messages\r\n"));
        var (runner, http) = await StackAsync(database, LlmProvider.Anthropic, new Uri($"http://127.0.0.1:{server.Port}"), new() { ["ANTHROPIC_API_KEY"] = Key });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
        Assert.Empty(elsewhere.Requests);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}

/// <summary>No wait before a transient retry, so tests do not sleep.</summary>
internal sealed class NoRetryDelay : IRetryDelay
{
    public Task WaitAsync(int retry, CancellationToken cancellationToken) => Task.CompletedTask;
}
