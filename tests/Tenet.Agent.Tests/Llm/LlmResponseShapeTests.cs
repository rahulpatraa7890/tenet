using System.Text;
using Tenet.Agent.Llm;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Llm;

// Responses that break off or are not what the API documents (T2.5 security review, DECISIONS P2-27): a body cut short
// is a failed call; a 200 that is not JSON, such as a proxy's HTML page, is an invalid output; and the 1 MiB limit
// (DECISIONS P2-25) holds whatever the headers say.
public sealed class LlmResponseShapeTests : IAsyncLifetime
{
    private const string Key = "test-key-1";

    private static readonly LlmCall<TestOutput> Call = new("T1", LlmTier.Small, 256, null, TestOutputJsonContext.Default.TestOutput, _ => true);

    private AgentTestDatabase database = null!;

    public async ValueTask InitializeAsync() => database = await AgentTestDatabase.CreateAsync();

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    private LlmInput Input => new([], [new PromptSection("message", database.Redactor.Redact("x"))]);

    private async Task<Result<TestOutput>> RunAgainstAsync(LlmProvider provider, byte[] rawResponse)
    {
        await using var server = new LocalHttpServer(_ => rawResponse);
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, provider, new Uri($"http://127.0.0.1:{server.Port}/v1"), new() { ["ANTHROPIC_API_KEY"] = Key, ["OPENAI_API_KEY"] = Key });
        using var _ = http;
        return await runner.RunAsync(Call, Input, TestContext.Current.CancellationToken);
    }

    private static byte[] Raw(string head, byte[] body) => [.. Encoding.ASCII.GetBytes(head), .. body];

    private Task<IReadOnlyList<string>> OutcomesAsync() => database.RowsAsync("SELECT outcome FROM llm_usage ORDER BY id;");

    // The server promises 1000 bytes, sends 20 and closes the connection.
    [Theory]
    [InlineData(LlmProvider.Anthropic)]
    [InlineData(LlmProvider.OpenAiCompatible)]
    public async Task ABodyCutShort_IsAFailedCall(LlmProvider provider)
    {
        var result = await RunAgainstAsync(provider, Raw(
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 1000\r\nConnection: close\r\n\r\n",
            Encoding.ASCII.GetBytes("{\"id\":\"m1\",\"type\":\"")));

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
        Assert.Equal(["failed"], await OutcomesAsync());
    }

    // JSON in the wrong shape from the OpenAI client is an invalid output, not an unhandled exception (re-review of T2.5).
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"choices\":\"x\"}")]
    public async Task JsonOfTheWrongShapeWithStatus200_IsAnInvalidOutput(string body)
    {
        var result = await RunAgainstAsync(LlmProvider.OpenAiCompatible, LocalHttpServer.Response(200, body));

        Assert.Equal(ErrorCode.LlmRefused, result.Error.Code);
        Assert.Equal(["invalid", "invalid", "invalid"], await OutcomesAsync());
    }

    [Theory]
    [InlineData(LlmProvider.Anthropic)]
    [InlineData(LlmProvider.OpenAiCompatible)]
    public async Task AnHtmlPageWithStatus200_IsAnInvalidOutput(LlmProvider provider)
    {
        var result = await RunAgainstAsync(provider, LocalHttpServer.Response(200, "<html><body>Sign in to the proxy</body></html>", "text/html"));

        Assert.Equal(ErrorCode.LlmRefused, result.Error.Code);
        Assert.Equal(["invalid", "invalid", "invalid"], await OutcomesAsync());
    }

    // Chunked transfer has no Content-Length, so only the limit while reading stops it.
    [Theory]
    [InlineData(LlmProvider.Anthropic)]
    [InlineData(LlmProvider.OpenAiCompatible)]
    public async Task AChunkedBodyOverOneMebibyte_IsAnInvalidOutput(LlmProvider provider)
    {
        var chunk = new string(' ', 64 * 1024);
        var body = new StringBuilder();
        for (var sent = 0; sent <= LlmLimits.MaxResponseBytes; sent += chunk.Length)
        {
            body.Append(FormattableString.Invariant($"{chunk.Length:x}\r\n")).Append(chunk).Append("\r\n");
        }

        body.Append("0\r\n\r\n");

        var result = await RunAgainstAsync(provider, Raw(
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n",
            Encoding.ASCII.GetBytes(body.ToString())));

        Assert.Equal(ErrorCode.LlmRefused, result.Error.Code);
        Assert.Equal(["invalid", "invalid", "invalid"], await OutcomesAsync());
    }

    // A Content-Length shorter than the body: only the promised bytes are read, and they are not a valid answer.
    [Theory]
    [InlineData(LlmProvider.Anthropic)]
    [InlineData(LlmProvider.OpenAiCompatible)]
    public async Task AShortContentLengthWithALongBody_ReadsOnlyThePromisedBytes(LlmProvider provider)
    {
        var longBody = new byte[2 * LlmLimits.MaxResponseBytes];
        Array.Fill(longBody, (byte)'x');

        var result = await RunAgainstAsync(provider, Raw(
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 10\r\nConnection: close\r\n\r\n", longBody));

        Assert.Equal(ErrorCode.LlmRefused, result.Error.Code);
        Assert.Equal(["invalid", "invalid", "invalid"], await OutcomesAsync());
    }
}
