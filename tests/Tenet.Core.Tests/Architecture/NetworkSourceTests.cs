using System.Text.RegularExpressions;

namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// The static half of the network test (SPEC.md §7.23; DECISIONS W4-f T4.14-1; FR-19, R-SEC-14): only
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
    [InlineData("    // HttpClient in a comment", false)]
    [InlineData("    /// <see cref=\"HttpClient\"/>", false)]
    [InlineData("        var text = \"Socket\";", false)]
    [InlineData("    private readonly IHttpClientOwner owner;", false)]
    [InlineData("    internal sealed class ResponseSizeLimitHandler : DelegatingHandler", false)]
    public void TheScanner_SeesEveryNetworkClient(string line, bool network)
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

    private static string CodeOf(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*'))
        {
            return "";
        }

        return Literal().Replace(line, "\"\"");
    }

    private static Regex Name(string identifier) => new(@"\b" + identifier + @"\b", RegexOptions.CultureInvariant);

    // The .NET and SDK types that open a connection or resolve a name: HTTP clients and handlers, sockets and their
    // namespace, TCP, UDP, WebSocket, QUIC, DNS, ICMP, mail, the legacy web clients, and the OpenAI client and transport
    // (built without a transport, the OpenAI client makes its own HttpClient). A DelegatingHandler only wraps one.
    [GeneratedRegex(
        @"\b(HttpClient|HttpClientHandler|SocketsHttpHandler|WinHttpHandler|HttpMessageInvoker|HttpClientPipelineTransport"
        + @"|Sockets|Socket|TcpClient|TcpListener|UdpClient|NetworkStream|WebSocket|ClientWebSocket|QuicConnection|QuicListener"
        + @"|Dns|Ping|SmtpClient|WebRequest|HttpWebRequest|WebClient|OpenAIClient)\b")]
    private static partial Regex NetworkApi();

    [GeneratedRegex(@"\b(Tenet\.Agent\.Llm|LlmHttpClientFactory|NetworkLearnLlm|ILearnLlm|IChatClient|ChatClientFactory)\b")]
    private static partial Regex LlmType();

    // A string or character literal on one line, with its escapes.
    [GeneratedRegex(@"@?""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'")]
    private static partial Regex Literal();
}
