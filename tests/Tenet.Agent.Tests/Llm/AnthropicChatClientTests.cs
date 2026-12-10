using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Core.Llm;

namespace Tenet.Agent.Tests.Llm;

// Tenet's own Anthropic adapter (DECISIONS P2-26) over a recording transport.
public sealed class AnthropicChatClientTests
{
    private sealed class RecordingTransport(int status, string body) : IAnthropicTransport
    {
        public List<(Uri Url, IReadOnlyList<KeyValuePair<string, string>> Headers, string Body)> Sent { get; } = [];

        public Task<AnthropicHttpResponse> PostAsync(
            Uri url, IReadOnlyList<KeyValuePair<string, string>> headers, byte[] jsonBody, CancellationToken cancellationToken)
        {
            Sent.Add((url, headers, Encoding.UTF8.GetString(jsonBody)));
            return Task.FromResult(new AnthropicHttpResponse(status, Encoding.UTF8.GetBytes(body)));
        }
    }

    private static readonly ChatMessage[] Messages = [new(ChatRole.System, "fixed"), new(ChatRole.User, "data")];

    private static ChatOptions Options(ReasoningEffort? effort = null) =>
        new() { MaxOutputTokens = 100, Reasoning = effort is null ? null : new ReasoningOptions { Effort = effort } };

    [Theory]
    [InlineData("https://gateway.example", "https://gateway.example/v1/messages")]
    [InlineData("https://gateway.example/anthropic/", "https://gateway.example/anthropic/v1/messages")]
    public async Task TheRequest_GoesToTheMessagesPathOfTheEndpoint(string endpoint, string expected)
    {
        var transport = new RecordingTransport(200, LlmTransportTests.AnthropicReply("{}"));

        await new AnthropicChatClient(transport, new Uri(endpoint), "k", "m").GetResponseAsync(Messages, Options(), Token);

        Assert.Equal(new Uri(expected), transport.Sent[0].Url);
    }

    [Theory]
    [InlineData(ReasoningEffort.Low, "low")]
    [InlineData(ReasoningEffort.Medium, "medium")]
    [InlineData(ReasoningEffort.High, "high")]
    [InlineData(ReasoningEffort.ExtraHigh, "xhigh")]
    public async Task Effort_IsSentAsOutputConfig(ReasoningEffort effort, string expected)
    {
        var transport = new RecordingTransport(200, LlmTransportTests.AnthropicReply("{}"));

        await new AnthropicChatClient(transport, new Uri("https://x.example"), "k", "m").GetResponseAsync(Messages, Options(effort), Token);

        using var body = JsonDocument.Parse(transport.Sent[0].Body);
        Assert.Equal(expected, body.RootElement.GetProperty("output_config").GetProperty("effort").GetString());
    }

    [Fact]
    public async Task WithoutEffort_NoOutputConfigIsSent()
    {
        var transport = new RecordingTransport(200, LlmTransportTests.AnthropicReply("{}"));

        await new AnthropicChatClient(transport, new Uri("https://x.example"), "k", "m").GetResponseAsync(Messages, Options(), Token);

        using var body = JsonDocument.Parse(transport.Sent[0].Body);
        Assert.False(body.RootElement.TryGetProperty("output_config", out _));
    }

    // R-SEC-13: tools in the options are never sent; the request type has no field for them.
    [Fact]
    public async Task ToolsInTheOptions_AreNeverSent()
    {
        var transport = new RecordingTransport(200, LlmTransportTests.AnthropicReply("{}"));
        var options = Options();
        options.Tools = [AIFunctionFactory.CreateDeclaration("run_shell", "runs a command", JsonDocument.Parse("{\"type\":\"object\"}").RootElement)];

        await new AnthropicChatClient(transport, new Uri("https://x.example"), "k", "m").GetResponseAsync(Messages, options, Token);

        Assert.DoesNotContain("run_shell", transport.Sent[0].Body, StringComparison.Ordinal);
        Assert.DoesNotContain("tools", transport.Sent[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnHttpError_Throws_WithTheProvidersMessage()
    {
        var transport = new RecordingTransport(400, "{\"type\":\"error\",\"error\":{\"type\":\"invalid_request_error\",\"message\":\"effort is not supported\"}}");

        var thrown = await Assert.ThrowsAsync<LlmHttpException>(
            () => new AnthropicChatClient(transport, new Uri("https://x.example"), "k", "m").GetResponseAsync(Messages, Options(), Token));

        Assert.Equal((400, "effort is not supported"), (thrown.StatusCode, thrown.ProviderMessage));
        Assert.DoesNotContain("effort", thrown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    public async Task AnUndocumentedBody_IsAnEmptyAnswer(string body)
    {
        var transport = new RecordingTransport(200, body);

        var response = await new AnthropicChatClient(transport, new Uri("https://x.example"), "k", "m").GetResponseAsync(Messages, Options(), Token);

        Assert.Equal(string.Empty, response.Text);
    }

    [Fact]
    public async Task WithoutMaxOutputTokens_IsABug()
    {
        var transport = new RecordingTransport(200, "{}");

        await Assert.ThrowsAsync<ArgumentException>(
            () => new AnthropicChatClient(transport, new Uri("https://x.example"), "k", "m").GetResponseAsync(Messages, new ChatOptions(), Token));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}
