using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Llm;

// SPEC.md §9 and §9.1 (DECISIONS P2-19): one runner per call does cache lookup, budget, request, validation, store and
// usage row. Tests use the scripted fake IChatClient (R-TEST-4) and a real temp-file database.
public sealed class LlmCallRunnerTests : IAsyncLifetime
{
    private const string Valid = "{\"IsCorrection\":true,\"RuleStatement\":\"Use the repository\",\"Confidence\":0.9}";
    private const string SmallModel = "small-model";

    private static readonly LlmCall<TestOutput> Call = new(
        "T1", LlmTier.Small, MaxOutputTokens: 512, ReasoningEffort.Low, TestOutputJsonContext.Default.TestOutput,
        output => output.Confidence is >= 0 and <= 1);

    private AgentTestDatabase database = null!;
    private ScriptedChatClient llm = null!;
    private LlmCallBudget budget = null!;

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        llm = new ScriptedChatClient();
        budget = new LlmCallBudget(10);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    private LlmCallRunner Runner(bool sendsEffort = true, IChatClient? client = null)
    {
        var tier = new LlmTierClient(SmallModel, new BudgetedChatClient(client ?? llm, budget));
        return new LlmCallRunner(
            new LlmClients(tier, new LlmTierClient("strong-model", tier.Client), sendsEffort),
            PromptLoaderTests.TestPrompts, database.Results, database.Usage, database.Redactor, database.Clock);
    }

    private LlmInput Input(string message = "no, call the repository instead") =>
        new([], [new PromptSection("message", database.Redactor.Redact(message))]);

    [Fact]
    public async Task ValidOutput_IsReturned_Stored_AndRecorded()
    {
        llm.Reply(Valid, new UsageDetails { InputTokenCount = 120, OutputTokenCount = 30, CachedInputTokenCount = 100 });

        var result = await Runner().RunAsync(Call, Input(), Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(new TestOutput(true, "Use the repository", 0.9), result.Value);
        Assert.Equal([Valid], await database.RowsAsync("SELECT output_json FROM llm_results;"));
        Assert.Equal(
            ["T1|small-model|120|100|0|30|valid|0"],
            await database.RowsAsync("SELECT call_id || '|' || model || '|' || input_tokens || '|' || cache_read_tokens || '|' || cache_write_tokens || '|' || output_tokens || '|' || outcome || '|' || from_cache FROM llm_usage;"));
    }

    // FR-19, R-SEC-13: the request offers the model no tools or functions; it is the prompt file then the data.
    [Fact]
    public async Task FR19_TheRequest_OffersNoTools()
    {
        llm.Reply(Valid);

        await Runner().RunAsync(Call, Input(), Token);

        var (messages, options) = Assert.Single(llm.Requests);
        Assert.NotNull(options);
        Assert.True(options.Tools is null || options.Tools.Count == 0);
        Assert.Null(options.ToolMode);
        Assert.Equal([ChatRole.System, ChatRole.User], messages.Select(message => message.Role));
        Assert.Equal(PromptLoaderTests.TestPrompts.Load("T1").Text, messages[0].Text);
        Assert.Equal("<data label=\"message\">\nno, call the repository instead\n</data>", messages[1].Text);
        Assert.Equal(512, options.MaxOutputTokens);
    }

    // PLAN.md T2.5 "Done when", SPEC.md §9.1 item 2: a repeated input is answered from the cache with no request, and
    // the cache hit does not count against the call budget (DECISIONS P2-19).
    [Fact]
    public async Task RepeatedInput_IsAnsweredFromTheCache_WithNoRequest()
    {
        llm.Reply(Valid);
        var runner = Runner();
        var first = await runner.RunAsync(Call, Input(), Token);

        var second = await runner.RunAsync(Call, Input(), Token);

        Assert.Equal(first.Value, second.Value);
        Assert.Single(llm.Requests);
        Assert.Equal(1, budget.Used);
        Assert.Equal(
            ["valid|0", "valid|1"],
            await database.RowsAsync("SELECT outcome || '|' || from_cache FROM llm_usage ORDER BY id;"));
    }

    // DECISIONS P2-27: a cached output that no longer passes the call's validation is not a hit; the new valid output
    // replaces it, and later runs are answered from the cache again.
    [Fact]
    public async Task ACachedOutputThatNoLongerValidates_IsReplacedByTheNewValidOutput()
    {
        const string Stricter = "{\"IsCorrection\":true,\"RuleStatement\":\"Use the repository\",\"Confidence\":0.97}";
        var strict = Call with { IsValid = output => output.Confidence >= 0.95 };
        llm.Reply(Valid).Reply(Stricter);
        var runner = Runner();
        await runner.RunAsync(Call, Input(), Token);

        var replaced = await runner.RunAsync(strict, Input(), Token);
        var cached = await runner.RunAsync(strict, Input(), Token);

        Assert.Equal(0.97, replaced.Value.Confidence);
        Assert.Equal(0.97, cached.Value.Confidence);
        Assert.Equal(2, llm.Requests.Count);
        Assert.Equal(["valid|0", "valid|0", "valid|1"], await database.RowsAsync("SELECT outcome || '|' || from_cache FROM llm_usage ORDER BY id;"));
        Assert.Equal([Stricter], await database.RowsAsync("SELECT output_json FROM llm_results;"));
    }

    [Fact]
    public async Task ADifferentInput_IsNotAnsweredFromTheCache()
    {
        llm.Reply(Valid).Reply(Valid);
        var runner = Runner();

        await runner.RunAsync(Call, Input("one"), Token);
        await runner.RunAsync(Call, Input("two"), Token);

        Assert.Equal(2, llm.Requests.Count);
    }

    // R-LLM-2: invalid output is retried at most twice, then recorded as a failure.
    [Fact]
    public async Task InvalidOutput_IsRetriedTwice_ThenAFailure()
    {
        llm.Reply("not json").Reply("{\"IsCorrection\":true,\"Confidence\":7}").Reply("[]");

        var result = await Runner().RunAsync(Call, Input(), Token);

        Assert.Equal(ErrorCode.LlmRefused, result.Error.Code);
        Assert.Equal(3, llm.Requests.Count);
        Assert.Empty(await database.RowsAsync("SELECT output_json FROM llm_results;"));
        Assert.Equal(["invalid", "invalid", "invalid"], await database.RowsAsync("SELECT outcome FROM llm_usage ORDER BY id;"));
    }

    [Fact]
    public async Task InvalidOutput_ThenValid_Succeeds()
    {
        llm.Reply("{\"Confidence\":5}").Reply(Valid);

        var result = await Runner().RunAsync(Call, Input(), Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(["invalid", "valid"], await database.RowsAsync("SELECT outcome FROM llm_usage ORDER BY id;"));
    }

    // Models often wrap JSON in a Markdown code fence; the fenced object is the output.
    [Fact]
    public async Task OutputInACodeFence_IsAccepted()
    {
        llm.Reply("```json\n" + Valid + "\n```");

        Assert.True((await Runner().RunAsync(Call, Input(), Token)).IsSuccess);
    }

    // R-PERF-4: a call past its time limit is an expected failure.
    [Fact]
    public async Task Timeout_IsAnExpectedFailure()
    {
        llm.Throw(new TaskCanceledException("timed out", new TimeoutException()));

        var result = await Runner().RunAsync(Call, Input(), Token);

        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
        Assert.Equal(["timeout"], await database.RowsAsync("SELECT outcome FROM llm_usage;"));
    }

    [Fact]
    public async Task AnHttpError_IsAFailedCall()
    {
        llm.Throw(new LlmHttpException(401, "invalid x-api-key"));

        var result = await Runner().RunAsync(Call, Input(), Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
        Assert.DoesNotContain("x-api-key", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(["failed"], await database.RowsAsync("SELECT outcome FROM llm_usage;"));
    }

    // R-SEC-16, DECISIONS P2-25: a response body over 1 MiB is an invalid output.
    [Fact]
    public async Task AResponseOverTheSizeLimit_IsAnInvalidOutput()
    {
        llm.Throw(new LlmResponseTooLargeException()).Reply(Valid);

        var result = await Runner().RunAsync(Call, Input(), Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(["invalid", "valid"], await database.RowsAsync("SELECT outcome FROM llm_usage ORDER BY id;"));
    }

    // R-LLM-6: when the budget is used up, no request is sent and the run stops cleanly.
    [Fact]
    public async Task BudgetUsedUp_SendsNoRequest()
    {
        budget = new LlmCallBudget(0);

        var result = await Runner().RunAsync(Call, Input(), Token);

        Assert.Equal(ErrorCode.LlmBudgetUsedUp, result.Error.Code);
        Assert.Empty(llm.Requests);
        Assert.Empty(await database.RowsAsync("SELECT outcome FROM llm_usage;"));
    }

    // R-PAT-10: with provider none nothing is sent anywhere and the call fails without an exception.
    [Fact]
    public async Task ProviderNone_SendsNothing_AndFails()
    {
        var result = await Runner(client: new NoLlmChatClient()).RunAsync(Call, Input(), Token);

        Assert.Equal(ErrorCode.LlmRefused, result.Error.Code);
    }

    // DECISIONS P3-5 (g): for a call that opts in (C3, C4), an empty reply is a failed request, not retried; other calls
    // keep treating it as invalid output.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEmptyReply_IsAFailedRequest_OnlyForACallThatSaysSo(bool emptyReplyFails)
    {
        llm.Reply("").Reply(" \n").Reply("");

        var result = await Runner().RunAsync(Call with { EmptyReplyFails = emptyReplyFails }, Input(), Token);

        Assert.Equal(emptyReplyFails ? ErrorCode.LlmRequestFailed : ErrorCode.LlmRefused, result.Error.Code);
        Assert.Equal(emptyReplyFails ? 1 : 3, llm.Requests.Count);
        Assert.Equal(
            emptyReplyFails ? ["failed"] : ["invalid", "invalid", "invalid"],
            await database.RowsAsync("SELECT outcome FROM llm_usage ORDER BY id;"));
    }

    // SPEC.md §9.1 item 5 (DECISIONS P2-18): effort is sent only for providers that support it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Effort_IsSentOnlyWhenTheProviderSupportsIt(bool sendsEffort)
    {
        llm.Reply(Valid);

        await Runner(sendsEffort).RunAsync(Call, Input(), Token);

        Assert.Equal(sendsEffort ? ReasoningEffort.Low : null, llm.Requests[0].Options?.Reasoning?.Effort);
    }

    // R-SEC-1, R-SEC-4: the input is redacted before it is sent, and the output before it is stored.
    [Fact]
    public async Task Secrets_ReachNeitherTheRequestNorTheCache()
    {
        const string key = "sk-ant-api03-" + "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdEfGh";
        llm.Reply("{\"IsCorrection\":true,\"RuleStatement\":\"never use " + key + "\",\"Confidence\":0.5}");

        var result = await Runner().RunAsync(Call, Input("use " + key + " here"), Token);

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(key, llm.Requests[0].Messages[1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(key, result.Value.RuleStatement, StringComparison.Ordinal);
        Assert.DoesNotContain(key, Assert.Single(await database.RowsAsync("SELECT output_json FROM llm_results;")), StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}
