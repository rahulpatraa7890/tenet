using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Core.Llm;

namespace Tenet.Agent.Tests.Llm;

// R-PAT-7: RetryingChatClient (DECISIONS P2-18, P2-19), BudgetedChatClient (R-LLM-6) and the null object (R-PAT-10).
public sealed class DecoratorTests
{
    private static readonly ChatMessage[] Messages = [new(ChatRole.User, "x")];

    private sealed class RecordingDelay : IRetryDelay
    {
        public List<int> Retries { get; } = [];

        public Task WaitAsync(int retry, CancellationToken cancellationToken)
        {
            Retries.Add(retry);
            return Task.CompletedTask;
        }
    }

    private static ChatOptions WithEffort() => new() { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low } };

    [Theory]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(529)]
    public async Task Transient_IsRetriedAtMostTwiceWithBackoff(int status)
    {
        var inner = new ScriptedChatClient().Throw(new LlmHttpException(status, "busy")).Throw(new LlmHttpException(status, "busy")).Reply("ok");
        var delay = new RecordingDelay();

        var response = await new RetryingChatClient(inner, delay).GetResponseAsync(Messages, null, Token);

        Assert.Equal("ok", response.Text);
        Assert.Equal([1, 2], delay.Retries);
    }

    [Fact]
    public async Task Transient_AThirdTime_Surfaces()
    {
        var inner = new ScriptedChatClient()
            .Throw(new LlmHttpException(503, "")).Throw(new LlmHttpException(503, "")).Throw(new LlmHttpException(503, ""));

        var thrown = await Assert.ThrowsAsync<LlmHttpException>(() => new RetryingChatClient(inner, new RecordingDelay()).GetResponseAsync(Messages, null, Token));

        Assert.Equal(503, thrown.StatusCode);
        Assert.Equal(3, inner.Requests.Count);
    }

    // The OpenAI client reports HTTP errors with its own exception type.
    [Fact]
    public async Task Transient_FromTheOpenAiClient_IsRetried()
    {
        var inner = new ScriptedChatClient().Throw(new ClientResultException(new FakeResponse(429))).Reply("ok");

        var response = await new RetryingChatClient(inner, new RecordingDelay()).GetResponseAsync(Messages, null, Token);

        Assert.Equal("ok", response.Text);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(404)]
    public async Task NotTransient_IsNotRetried(int status)
    {
        var inner = new ScriptedChatClient().Throw(new LlmHttpException(status, "bad"));

        await Assert.ThrowsAsync<LlmHttpException>(() => new RetryingChatClient(inner, new RecordingDelay()).GetResponseAsync(Messages, null, Token));

        Assert.Single(inner.Requests);
    }

    // SPEC.md §9.1 item 5, DECISIONS P2-18: a "parameter not supported" 400 is retried once without effort, and the
    // model is not sent effort again in this run.
    [Fact]
    public async Task EffortRejected_IsRetriedOnceWithoutEffort_AndRemembered()
    {
        var inner = new ScriptedChatClient()
            .Throw(new LlmHttpException(400, "output_config.effort: this model does not support effort"))
            .Reply("first")
            .Reply("second");
        var client = new RetryingChatClient(inner, new RecordingDelay());

        await client.GetResponseAsync(Messages, WithEffort(), Token);
        await client.GetResponseAsync(Messages, WithEffort(), Token);

        Assert.Equal(
            [ReasoningEffort.Low, null, null],
            inner.Requests.Select(request => request.Options?.Reasoning?.Effort));
    }

    [Fact]
    public async Task EffortRejected_ByTheOpenAiClient_IsRetriedWithoutEffort()
    {
        var inner = new ScriptedChatClient()
            .Throw(new ClientResultException("Unsupported parameter: 'reasoning_effort' is not supported with this model.", new FakeResponse(400)))
            .Reply("ok");

        var response = await new RetryingChatClient(inner, new RecordingDelay()).GetResponseAsync(Messages, WithEffort(), Token);

        Assert.Equal("ok", response.Text);
        Assert.Null(inner.Requests[1].Options?.Reasoning);
    }

    [Fact]
    public async Task ABadRequestWithoutEffort_IsNotRetried()
    {
        var inner = new ScriptedChatClient().Throw(new LlmHttpException(400, "effort: not supported"));

        await Assert.ThrowsAsync<LlmHttpException>(() => new RetryingChatClient(inner, new RecordingDelay()).GetResponseAsync(Messages, new ChatOptions(), Token));
    }

    [Fact]
    public async Task Budget_TakesOneCallPerRequest_AndSendsNoneWhenUsedUp()
    {
        var inner = new ScriptedChatClient().Reply("a").Reply("b");
        var budget = new LlmCallBudget(2);
        var client = new BudgetedChatClient(inner, budget);

        await client.GetResponseAsync(Messages, null, Token);
        await client.GetResponseAsync(Messages, null, Token);
        await Assert.ThrowsAsync<LlmBudgetExhaustedException>(() => client.GetResponseAsync(Messages, null, Token));

        Assert.Equal(2, budget.Used);
        Assert.Equal(2, inner.Requests.Count);
    }

    // DECISIONS P2-19: transient retries inside the budget count as one call.
    [Fact]
    public async Task Budget_CountsTransientRetriesAsOneCall()
    {
        var inner = new ScriptedChatClient().Throw(new LlmHttpException(503, "")).Reply("ok");
        var budget = new LlmCallBudget(1);

        await new BudgetedChatClient(new RetryingChatClient(inner, new RecordingDelay()), budget).GetResponseAsync(Messages, null, Token);

        Assert.Equal(1, budget.Used);
    }

    [Fact]
    public async Task NoLlmChatClient_AnswersEmpty()
    {
        using var client = new NoLlmChatClient();

        var response = await client.GetResponseAsync(Messages, null, Token);

        Assert.Empty(response.Messages);
        Assert.Empty(await client.GetStreamingResponseAsync(Messages, null, Token).ToListAsync(Token));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeResponse(int status) : PipelineResponse
    {
        public override int Status => status;

        public override string ReasonPhrase => "test";

        public override Stream? ContentStream { get; set; } = new MemoryStream();

        public override BinaryData Content => BinaryData.FromString(string.Empty);

        protected override PipelineResponseHeaders HeadersCore => throw new NotSupportedException();

        public override BinaryData BufferContent(CancellationToken cancellationToken = default) => Content;

        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(Content);

        public override void Dispose()
        {
        }
    }
}
