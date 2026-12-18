using System.Text;
using System.Text.RegularExpressions;

namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// The static half of the network test (SPEC.md §7.23; DECISIONS W4-f T4.14-1, T4.14-4; FR-19, R-SEC-14): only
/// <c>Tenet.Agent/Llm/LlmHttpClientFactory</c> touches <c>HttpClient</c>, sockets or another network client, and no
/// composition root of the offline verbs builds it. It is built only by <c>NetworkLearnLlm</c>, which only the full
/// composition root creates and only <c>tenet learn</c>'s handler receives (as <c>ILearnLlm</c>); the hook composition
/// root never names either. The runtime half is <c>OfflineVerbProcessTests</c> in Tenet.Cli.Tests.
/// </summary>
public sealed partial class NetworkSourceTests
{
    private const string HttpOwner = "src/Tenet.Agent/Llm/LlmHttpClientFactory.cs";
    private const string NetworkLearnLlm = "src/Tenet.Cli/Learn/NetworkLearnLlm.cs";
    private const string LearnLlmInterface = "src/Tenet.Cli/Learn/ILearnLlm.cs";
    private const string LearnHandler = "src/Tenet.Cli/Learn/LearnHandler.cs";
    private const string CompositionRoot = "src/Tenet.Cli/CompositionRoot.cs";
    private const string HookCompositionRoot = "src/Tenet.Cli/HookCompositionRoot.cs";

    [Fact]
    public void FR19_OnlyLlmHttpClientFactory_TouchesHttpClientOrSockets()
    {
        Assert.Equal([HttpOwner], SourceFilesMatching(NetworkApi()));
    }

    [Fact]
    public void FR19_OnlyNetworkLearnLlm_BuildsLlmHttpClientFactory()
    {
        Assert.Equal([HttpOwner, NetworkLearnLlm], SourceFilesMatching(Name("LlmHttpClientFactory")));
    }

    [Fact]
    public void FR19_OnlyTheFullCompositionRoot_CreatesNetworkLearnLlm()
    {
        Assert.Equal([CompositionRoot, NetworkLearnLlm], SourceFilesMatching(Name("NetworkLearnLlm")));
    }

    // The LLM of a learn run reaches no handler but learn's: no other file can name the type it would need.
    [Fact]
    public void FR19_OnlyTheLearnVerb_ReceivesTheLearnLlm()
    {
        Assert.Equal([CompositionRoot, LearnLlmInterface, LearnHandler, NetworkLearnLlm], SourceFilesMatching(Name("ILearnLlm")));
    }

    // The hook graph (every `tenet hook` call) names no LLM type at all.
    [Fact]
    public void FR19_TheHookCompositionRoot_NamesNoLlmType()
    {
        var code = File.ReadLines(Path.Combine(RepositoryRoot.Find(), HookCompositionRoot)).Select(CodeOf);

        Assert.DoesNotContain(code, line => LlmType().IsMatch(line));
    }

    // The scanner itself, on planted lines: each network client counts in any spelling; a comment, a string, or a name
    // that only contains the word does not.
    [Theory]
    [InlineData("    private readonly HttpClient client;", true)]
    [InlineData("        var handler = new SocketsHttpHandler();", true)]
    [InlineData("        using var socket = new System.Net.Sockets.Socket(family, type, protocol);", true)]
    [InlineData("using System.Net.Sockets;", true)]
    [InlineData("        var client = new TcpClient(\"example.org\", 80);", true)]
    [InlineData("        var listener = new TcpListener(address, 0);", true)]
    [InlineData("        var udp = new UdpClient();", true)]
    [InlineData("        var addresses = await Dns.GetHostAddressesAsync(host);", true)]
    [InlineData("        using var ws = new ClientWebSocket();", true)]
    [InlineData("        var request = WebRequest.Create(uri);", true)]
    [InlineData("        using var web = new WebClient();", true)]
    [InlineData("        var reply = await new Ping().SendPingAsync(host);", true)]
    [InlineData("        var openAi = new OpenAIClient(credential, options);", true)]
    [InlineData("        Transport = new HttpClientPipelineTransport(client),", true)]
    [InlineData("        ChatClient chat = openAi.GetChatClient(model);", true)]
    [InlineData("        var embeddings = new EmbeddingClient(model, credential);", true)]
    [InlineData("        var responses = new OpenAIResponseClient(model, credential);", true)]
    [InlineData("        var pipeline = ClientPipeline.Create(options);", true)]
    [InlineData("        using var listener = new HttpListener();", true)]
    [InlineData("        using var tls = new SslStream(stream);", true)]
    [InlineData("        using var tls = new System.Net.Security.SslStream(stream);", true)]
    [InlineData("    private readonly IChatClient chat;", false)]
    [InlineData("        var chat = new AnthropicChatClient(http, options);", false)]
    [InlineData("        var chat = ChatClientFactory.Create(config);", false)]
    [InlineData("    internal sealed class RetryingChatClient : IChatClient", false)]
    [InlineData("    private readonly IOpenAiChatClientFactory openAi;", false)]
    [InlineData("        var options = new ClientPipelineOptions();", false)]
    [InlineData("    // HttpClient in a comment", false)]
    [InlineData("    /// <see cref=\"HttpClient\"/>", false)]
    [InlineData("        var text = \"Socket\";", false)]
    [InlineData("    private readonly IHttpClientOwner owner;", false)]
    [InlineData("    internal sealed class ResponseSizeLimitHandler : DelegatingHandler", false)]
    public void TheScanner_SeesEveryNetworkClient(string line, bool network)
    {
        Assert.Equal(network, NetworkApi().IsMatch(CodeOf(line)));
    }

    // The holes of an interpolated string are code, in every string form; the text around them, escaped braces, a plain
    // string that only looks like a hole, and a trailing comment are not. A quote inside a character literal or a hole's own
    // string does not end or start a string early.
    [Theory]
    [InlineData("        var text = $\"{new HttpClient()}\";", true)]
    [InlineData("        var text = $\"sent: {new HttpClient().Timeout}.\";", true)]
    [InlineData("        var text = $@\"{new HttpClient()}\";", true)]
    [InlineData("        var text = @$\"{new HttpClient()}\";", true)]
    [InlineData("        var text = $\"\"\"{new HttpClient()}\"\"\";", true)]
    [InlineData("        var text = $$\"\"\"{{new HttpClient()}}\"\"\";", true)]
    [InlineData("        var text = $\"{Name(\"a\")} {new HttpClient()}\";", true)]
    [InlineData("        var text = $\"{(ok ? \"a\" : \"b\")}{Dns.GetHostName()}\";", true)]
    [InlineData("        var text = $\"{$\"{new HttpClient()}\"}\";", true)]
    [InlineData("        var text = $\"{{ {new HttpClient()} }}\";", true)]
    [InlineData("        var quote = '\"'; var client = new HttpClient();", true)]
    [InlineData("        var quote = '\\''; var client = new HttpClient();", true)]
    [InlineData("        var text = \"a\\\"b\"; var client = new HttpClient();", true)]
    [InlineData("        var text = @\"a\"\"b\"; var client = new HttpClient();", true)]
    [InlineData("        var text = $\"{{HttpClient}}\";", false)]
    [InlineData("        var text = $\"{count} HttpClient\";", false)]
    [InlineData("        var text = \"{new HttpClient()}\";", false)]
    [InlineData("        var text = @\"{new HttpClient()}\";", false)]
    [InlineData("        var text = \"\"\"{new HttpClient()}\"\"\";", false)]
    [InlineData("        var text = $$\"\"\"{new HttpClient()}\"\"\";", false)]
    [InlineData("        var text = $\"{Name(\"HttpClient\")}\";", false)]
    [InlineData("        var count = 1; // a HttpClient would go here", false)]
    public void TheScanner_SeesCodeInsideInterpolationHoles(string line, bool network)
    {
        Assert.Equal(network, NetworkApi().IsMatch(CodeOf(line)));
    }

    // Code only: comments and the text inside string and character literals may name anything.
    private static List<string> SourceFilesMatching(Regex pattern)
    {
        var root = RepositoryRoot.Find();
        return Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !path.Contains("/obj/", StringComparison.Ordinal) && !path.Contains("/bin/", StringComparison.Ordinal))
            .Where(path => File.ReadLines(Path.Combine(root, path)).Any(line => pattern.IsMatch(CodeOf(line))))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    // The code of one line: a comment and the text of each string and character literal are dropped, but the holes of an
    // interpolated string ($"…", $@"…", @$"…", $"""…""", $$"""…""") are code and stay, so `$"{new HttpClient()}"` is seen
    // (DECISIONS W4-f T4.14-4). Each literal becomes "" followed by its holes.
    private static string CodeOf(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*'))
        {
            return "";
        }

        var code = new StringBuilder();
        var at = 0;
        CopyCode(line, ref at, code, inHole: false);
        return code.ToString();
    }

    // Copies code from `at` to the end of the line or, in a hole, to the brace that closes it (consumed).
    private static void CopyCode(string line, ref int at, StringBuilder code, bool inHole)
    {
        var depth = 0;
        while (at < line.Length)
        {
            var c = line[at];
            if (c == '/' && at + 1 < line.Length && line[at + 1] == '/')
            {
                at = line.Length;
                return;
            }

            if (StringStart(line, at) is { } literal)
            {
                at = literal.ContentStart;
                code.Append("\"\"");
                SkipString(line, ref at, code, literal);
                continue;
            }

            if (c == '\'' && CharacterLiteralEnd(line, at) is { } end)
            {
                at = end + 1;
                code.Append("''");
                continue;
            }

            if (inHole && c is '{' or '(' or '[')
            {
                depth++;
            }
            else if (inHole && c is '}' or ')' or ']')
            {
                if (depth == 0 && c == '}')
                {
                    at++;
                    return;
                }

                depth--;
            }

            code.Append(c);
            at++;
        }
    }

    // Skips the text of a string literal up to and past its closing quotes; each hole's code is copied, between spaces.
    private static void SkipString(string line, ref int at, StringBuilder code, StringLiteral literal)
    {
        while (at < line.Length)
        {
            var c = line[at];
            if (c == '"' && literal.Quotes >= 3)
            {
                var run = Run(line, at, '"');
                at += run;
                if (run >= literal.Quotes)
                {
                    return;
                }

                continue;
            }

            if (c == '"')
            {
                // In a verbatim string `""` is an escaped quote; any other quote ends the string.
                if (literal.Verbatim && at + 1 < line.Length && line[at + 1] == '"')
                {
                    at += 2;
                    continue;
                }

                at++;
                return;
            }

            // A regular string escapes with a backslash; verbatim and raw strings have no escapes.
            if (c == '\\' && !literal.Verbatim && literal.Quotes < 3)
            {
                at += 2;
                continue;
            }

            if (c == '{' && literal.Dollars > 0)
            {
                // A raw string opens a hole with as many braces as it has dollars (more braces before them are text); a
                // one-dollar string opens one with a single brace, and `{{` is an escaped brace.
                var run = Run(line, at, '{');
                var opens = literal.Quotes >= 3 ? run >= literal.Dollars : run == 1;
                at += literal.Quotes >= 3 ? run : Math.Min(run, 2);
                if (opens)
                {
                    code.Append(' ');
                    CopyCode(line, ref at, code, inHole: true);
                    code.Append(' ');
                    for (var extra = 1; extra < literal.Dollars && at < line.Length && line[at] == '}'; extra++)
                    {
                        at++;
                    }
                }

                continue;
            }

            at++;
        }
    }

    // A string literal starting at `at`: its `$` count, whether it is verbatim (`@`), its opening quote count (3 or more
    // for a raw string) and where its text starts; null when no string starts there.
    private static StringLiteral? StringStart(string line, int at)
    {
        var next = at;
        var dollars = Run(line, next, '$');
        next += dollars;
        var verbatim = next < line.Length && line[next] == '@';
        if (verbatim)
        {
            next++;
            var after = Run(line, next, '$');
            dollars += after;
            next += after;
        }

        if (next >= line.Length || line[next] != '"')
        {
            return null;
        }

        var quotes = Run(line, next, '"');
        return quotes >= 3 && !verbatim
            ? new StringLiteral(dollars, false, quotes, next + quotes)
            : new StringLiteral(dollars, verbatim, 1, next + 1);
    }

    // The index of the quote that closes the character literal starting at `at`, or null when it is not one.
    private static int? CharacterLiteralEnd(string line, int at)
    {
        var from = at + (at + 1 < line.Length && line[at + 1] == '\\' ? 3 : 2);
        var end = from < line.Length ? line.IndexOf('\'', from) : -1;
        return end < 0 ? null : end;
    }

    private static int Run(string line, int at, char repeated)
    {
        var end = at;
        while (end < line.Length && line[end] == repeated)
        {
            end++;
        }

        return end - at;
    }

    private sealed record StringLiteral(int Dollars, bool Verbatim, int Quotes, int ContentStart);

    private static Regex Name(string identifier) => new(@"\b" + identifier + @"\b", RegexOptions.CultureInvariant);

    // The .NET and SDK types that open a connection, listen, or resolve a name: HTTP clients, handlers and the HTTP
    // listener, sockets and their namespace, TCP, UDP, TLS streams, WebSocket, QUIC, DNS, ICMP, mail, the legacy web
    // clients, and the OpenAI clients, pipeline and transport (built without a transport, an OpenAI client or pipeline
    // makes its own HttpClient; DECISIONS W4-f T4.14-4). Whole words only, so Tenet's own IChatClient,
    // AnthropicChatClient and ChatClientFactory do not count. A DelegatingHandler only wraps a handler.
    [GeneratedRegex(
        @"\b(HttpClient|HttpClientHandler|SocketsHttpHandler|WinHttpHandler|HttpMessageInvoker|HttpClientPipelineTransport"
        + @"|HttpListener|Sockets|Socket|TcpClient|TcpListener|UdpClient|NetworkStream|SslStream|WebSocket|ClientWebSocket"
        + @"|QuicConnection|QuicListener|Dns|Ping|SmtpClient|WebRequest|HttpWebRequest|WebClient"
        + @"|OpenAIClient|ChatClient|EmbeddingClient|OpenAIResponseClient|ClientPipeline)\b")]
    private static partial Regex NetworkApi();

    [GeneratedRegex(@"\b(Tenet\.Agent\.Llm|LlmHttpClientFactory|NetworkLearnLlm|ILearnLlm|IChatClient|ChatClientFactory)\b")]
    private static partial Regex LlmType();
}
