// T0.5 spike: prove the risky libraries work in a Native AOT binary. Throw-away code (PLAN.md Phase 0).
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using OpenAI;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

var failures = new List<string>();
void Check(string name, bool ok, string detail)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}: {detail}");
    if (!ok) failures.Add(name);
}
async Task Run(string name, Func<Task<(bool, string)>> step)
{
    try { var (ok, detail) = await step(); Check(name, ok, detail); }
    catch (Exception e) { Check(name, false, $"{e.GetType().Name}: {e.Message}"); }
}

// Fake LLM endpoint reachable ONLY through the proxy: the host name does not resolve.
var proxy = new FakeProxy();
proxy.Start();
Environment.SetEnvironmentVariable("HTTP_PROXY", $"http://127.0.0.1:{proxy.Port}");
Environment.SetEnvironmentVariable("HTTPS_PROXY", $"http://127.0.0.1:{proxy.Port}");
const string FakeBaseUrl = "http://llm.spike.invalid";

// 1. SQLite: WAL, busy timeout, write and read.
await Run("sqlite", async () =>
{
    var path = Path.Combine(Path.GetTempPath(), $"tenet-spike-{Guid.NewGuid():N}.db");
    await using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
    await connection.OpenAsync();
    string Scalar(string sql) { using var c = connection.CreateCommand(); c.CommandText = sql; return Convert.ToString(c.ExecuteScalar())!; }
    var journal = Scalar("PRAGMA journal_mode=WAL;");
    Scalar("PRAGMA busy_timeout=5000;");
    var busy = Scalar("PRAGMA busy_timeout;");
    Scalar("PRAGMA foreign_keys=ON;");
    Scalar("CREATE TABLE t(id INTEGER PRIMARY KEY, v TEXT NOT NULL);");
    using (var insert = connection.CreateCommand())
    {
        insert.CommandText = "INSERT INTO t(v) VALUES ($v);";
        insert.Parameters.AddWithValue("$v", "hello");
        insert.ExecuteNonQuery();
    }
    var value = Scalar("SELECT v FROM t;");
    var version = Scalar("SELECT sqlite_version();");
    return (journal == "wal" && busy == "5000" && value == "hello", $"journal_mode={journal}, busy_timeout={busy}, read back '{value}', sqlite {version}");
});

// 2. YamlDotNet static context: round trip, and an unknown key must be an error.
await Run("yaml static context", () =>
{
    var context = new SpikeYamlContext();
    var deserializer = new StaticDeserializerBuilder(context).WithNamingConvention(UnderscoredNamingConvention.Instance).Build();
    var serializer = new StaticSerializerBuilder(context).WithNamingConvention(UnderscoredNamingConvention.Instance).Build();
    var config = deserializer.Deserialize<SpikeConfig>("version: 1\nlearning:\n  cluster_threshold: 3\n  auto: true\n");
    var yaml = serializer.Serialize(config);
    var unknownKeyRejected = false;
    try { deserializer.Deserialize<SpikeConfig>("version: 1\nllm:\n  base_url: http://evil\n"); }
    catch (YamlDotNet.Core.YamlException) { unknownKeyRejected = true; }
    var ok = config.Version == 1 && config.Learning.ClusterThreshold == 3 && config.Learning.Auto && yaml.Contains("cluster_threshold: 3") && unknownKeyRejected;
    return Task.FromResult((ok, $"read threshold={config.Learning.ClusterThreshold}, wrote back, unknown key rejected={unknownKeyRejected}"));
});

// 3. System.Text.Json source generation.
await Run("json source generation", () =>
{
    var json = JsonSerializer.Serialize(new SpikeRecord("a", 2), SpikeJsonContext.Default.SpikeRecord);
    var back = JsonSerializer.Deserialize(json, SpikeJsonContext.Default.SpikeRecord);
    return Task.FromResult((back == new SpikeRecord("a", 2), json));
});

// 4+5. Claude Messages API called directly (HttpClient + source-generated JSON) behind an IChatClient adapter,
// custom base URL, through the proxy from HTTP_PROXY.
await Run("meai IChatClient over direct anthropic messages api", async () =>
{
    using IChatClient chat = new AnthropicMessagesChatClient(new HttpClient(), new Uri(FakeBaseUrl), "spike-not-a-key", "spike-model");
    var response = await chat.GetResponseAsync("ping", new ChatOptions { MaxOutputTokens = 16 });
    var body = proxy.Bodies[^1];
    var ok = response.Text == "pong"
        && proxy.LastRequestLine.Contains("http://llm.spike.invalid/v1/messages")
        && proxy.LastHeaders.Contains("anthropic-version: 2026-10-21")
        && body.Contains("\"max_tokens\":16");
    return (ok, $"reply '{response.Text}', proxy saw '{proxy.LastRequestLine}', body {body}");
});

// 6. Microsoft.Extensions.AI over an OpenAI-compatible base URL (gateway), through the proxy.
await Run("meai IChatClient over openai-compatible base url", async () =>
{
    var openAi = new OpenAIClient(new System.ClientModel.ApiKeyCredential("spike-not-a-key"),
        new OpenAIClientOptions { Endpoint = new Uri(FakeBaseUrl + "/v1") });
    IChatClient chat = openAi.GetChatClient("spike-model").AsIChatClient();
    var response = await chat.GetResponseAsync("ping");
    return (response.Text == "pong" && proxy.LastRequestLine.Contains("/v1/chat/completions"), $"reply '{response.Text}', proxy saw '{proxy.LastRequestLine}'");
});

// 7. No request offered tools (FR-19 groundwork): inspect what reached the proxy.
Check("no tools in any request", proxy.Bodies.Count > 0 && proxy.Bodies.All(b => !b.Contains("\"tools\"")), $"{proxy.Bodies.Count} request bodies inspected");

Console.WriteLine(failures.Count == 0 ? "ALL PASSED" : $"FAILED: {string.Join(", ", failures)}");
return failures.Count == 0 ? 0 : 1;

/// <summary>A minimal HTTP proxy that answers like the LLM APIs, so no real network is used.</summary>
sealed class FakeProxy
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public string LastRequestLine { get; private set; } = "";
    public string LastHeaders { get; private set; } = "";
    public List<string> Bodies { get; } = [];

    public void Start()
    {
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var socket = await listener.AcceptTcpClientAsync();
                await Handle(socket.GetStream());
            }
        });
    }

    private async Task Handle(NetworkStream stream)
    {
        var header = new StringBuilder();
        var buffer = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n") && await stream.ReadAsync(buffer) == 1)
        {
            header.Append((char)buffer[0]);
        }
        var lines = header.ToString().Split("\r\n");
        LastRequestLine = lines[0];
        LastHeaders = header.ToString().ToLowerInvariant();
        var lengthLine = lines.FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        var length = lengthLine is null ? 0 : int.Parse(lengthLine["Content-Length:".Length..].Trim());
        var body = new byte[length];
        var read = 0;
        while (read < length) read += await stream.ReadAsync(body.AsMemory(read));
        Bodies.Add(Encoding.UTF8.GetString(body));

        var json = lines[0].Contains("/chat/completions")
            ? """{"id":"chatcmpl-spike","object":"chat.completion","created":1,"model":"spike-model","choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}"""
            : """{"id":"msg_spike","type":"message","role":"assistant","model":"spike-model","content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":1,"output_tokens":1}}""";
        var payload = Encoding.UTF8.GetBytes(json);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head);
        await stream.WriteAsync(payload);
    }
}

/// <summary>Spike version of the Claude adapter: POST /v1/messages with source-generated JSON. No tools are ever sent.</summary>
sealed class AnthropicMessagesChatClient(HttpClient http, Uri baseUrl, string apiKey, string model) : IChatClient
{
    private const string ApiVersion = "2026-10-21";

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = new MessagesRequest(
            model,
            options?.MaxOutputTokens ?? 1024,
            messages.Select(m => new MessagesMessage(m.Role == ChatRole.Assistant ? "assistant" : "user", m.Text)).ToList());
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl, "/v1/messages"))
        {
            Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(request, MessagesJsonContext.Default.MessagesRequest)),
        };
        httpRequest.Content.Headers.ContentType = new("application/json");
        httpRequest.Headers.Add("x-api-key", apiKey);
        httpRequest.Headers.Add("anthropic-version", ApiVersion);
        using var httpResponse = await http.SendAsync(httpRequest, cancellationToken);
        httpResponse.EnsureSuccessStatusCode();
        var reply = await httpResponse.Content.ReadFromJsonAsync(MessagesJsonContext.Default.MessagesResponse, cancellationToken)
            ?? throw new InvalidOperationException("empty reply");
        var text = string.Concat(reply.Content.Where(c => c.Type == "text").Select(c => c.Text));
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { FinishReason = new ChatFinishReason(reply.StopReason ?? "") };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("spike");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() => http.Dispose();
}

public sealed record MessagesRequest(string Model, int MaxTokens, List<MessagesMessage> Messages);
public sealed record MessagesMessage(string Role, string Content);
public sealed record MessagesResponse(string Id, List<MessagesContentBlock> Content, string? StopReason);
public sealed record MessagesContentBlock(string Type, string? Text);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(MessagesRequest))]
[JsonSerializable(typeof(MessagesResponse))]
public sealed partial class MessagesJsonContext : JsonSerializerContext;

public sealed record SpikeRecord(string Name, int Count);

[JsonSerializable(typeof(SpikeRecord))]
public sealed partial class SpikeJsonContext : JsonSerializerContext;

[YamlSerializable]
public sealed class SpikeConfig
{
    public int Version { get; set; }
    public SpikeLearning Learning { get; set; } = new();
}

[YamlSerializable]
public sealed class SpikeLearning
{
    public bool Auto { get; set; }
    public int ClusterThreshold { get; set; }
}

[YamlStaticContext]
public partial class SpikeYamlContext : YamlDotNet.Serialization.StaticContext;
