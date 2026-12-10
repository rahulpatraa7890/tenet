using Tenet.Agent.Llm;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Llm;

// SPEC.md §5.1: HTTPS_PROXY, NO_PROXY and SSL_CERT_FILE (with its 1 MiB limit, DECISIONS P2-25) are honoured.
public sealed class LlmNetworkTests : IAsyncLifetime
{
    private const string Valid = "{\"IsCorrection\":true,\"RuleStatement\":\"Use the repository\",\"Confidence\":0.9}";
    private const string UnreachableHost = "llm.tenet-test.invalid";

    private static readonly LlmCall<TestOutput> Call = new("T1", LlmTier.Small, 256, null, TestOutputJsonContext.Default.TestOutput, _ => true);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "tenet-tests", Guid.NewGuid().ToString("N"));
    private AgentTestDatabase database = null!;

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(folder);
        database = await AgentTestDatabase.CreateAsync();
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        Directory.Delete(folder, recursive: true);
        return ValueTask.CompletedTask;
    }

    private LlmInput Input => new([], [new PromptSection("message", database.Redactor.Redact("x"))]);

    private string WriteFile(string name, byte[] bytes)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // The proxy answers every CONNECT with 403, so the call fails, but only after the proxy saw where it was going.
    [Theory]
    [InlineData(LlmProvider.Anthropic)]
    [InlineData(LlmProvider.OpenAi)]
    public async Task HttpsProxy_CarriesTheRequest(LlmProvider provider)
    {
        await using var proxy = new LocalHttpServer(_ => LocalHttpServer.Response(403, "no"));
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, provider, new Uri($"https://{UnreachableHost}/v1"),
            new() { ["HTTPS_PROXY"] = $"http://127.0.0.1:{proxy.Port}", ["ANTHROPIC_API_KEY"] = "k", ["OPENAI_API_KEY"] = "k" });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal($"CONNECT {UnreachableHost}:443 HTTP/1.1", Assert.Single(proxy.Requests).RequestLine);
    }

    [Theory]
    [InlineData("tenet-test.invalid")]
    [InlineData(".tenet-test.invalid")]
    [InlineData("*.tenet-test.invalid")]
    [InlineData("other.example, llm.tenet-test.invalid:443")]
    [InlineData("*")]
    public async Task NoProxy_BypassesTheProxy(string noProxy)
    {
        await using var proxy = new LocalHttpServer(_ => LocalHttpServer.Response(403, "no"));
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, LlmProvider.Anthropic, new Uri($"https://{UnreachableHost}"),
            new() { ["HTTPS_PROXY"] = $"http://127.0.0.1:{proxy.Port}", ["NO_PROXY"] = noProxy, ["ANTHROPIC_API_KEY"] = "k" });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.False(result.IsSuccess);
        Assert.Empty(proxy.Requests);
    }

    [Fact]
    public async Task LowerCaseVariables_AreHonouredToo()
    {
        await using var proxy = new LocalHttpServer(_ => LocalHttpServer.Response(403, "no"));
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, LlmProvider.Anthropic, new Uri($"https://{UnreachableHost}"),
            new() { ["https_proxy"] = $"127.0.0.1:{proxy.Port}", ["ANTHROPIC_API_KEY"] = "k" });
        using var _ = http;

        await runner.RunAsync(Call, Input, Token);

        Assert.Single(proxy.Requests);
    }

    // A private certificate authority in SSL_CERT_FILE is trusted beside the operating system's store.
    [Fact]
    public async Task SslCertFile_TrustsAPrivateAuthority()
    {
        using var certificates = new TestCertificates();
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(200, LlmTransportTests.AnthropicReply(Valid)), certificates.Server);
        var bundle = WriteFile("ca.pem", System.Text.Encoding.ASCII.GetBytes(certificates.AuthorityPem));
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, LlmProvider.Anthropic, new Uri($"https://localhost:{server.Port}"), new() { ["SSL_CERT_FILE"] = bundle, ["ANTHROPIC_API_KEY"] = "k" });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task WithoutSslCertFile_APrivateAuthorityIsNotTrusted()
    {
        using var certificates = new TestCertificates();
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(200, LlmTransportTests.AnthropicReply(Valid)), certificates.Server);
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, LlmProvider.Anthropic, new Uri($"https://localhost:{server.Port}"), new() { ["ANTHROPIC_API_KEY"] = "k" });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
    }

    // The bundle widens trust in the authority, never in the host name.
    [Fact]
    public async Task SslCertFile_StillChecksTheHostName()
    {
        using var certificates = new TestCertificates("other.example");
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(200, LlmTransportTests.AnthropicReply(Valid)), certificates.Server);
        var bundle = WriteFile("ca.pem", System.Text.Encoding.ASCII.GetBytes(certificates.AuthorityPem));
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, LlmProvider.Anthropic, new Uri($"https://localhost:{server.Port}"), new() { ["SSL_CERT_FILE"] = bundle, ["ANTHROPIC_API_KEY"] = "k" });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
    }

    // DECISIONS P2-27: a certificate the private authority issued only for client authentication is no server's.
    [Fact]
    public async Task SslCertFile_RequiresTheServerAuthenticationUsage()
    {
        using var certificates = new TestCertificates(extendedKeyUsage: TestCertificates.ClientAuthentication);
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Response(200, LlmTransportTests.AnthropicReply(Valid)), certificates.Server);
        var bundle = WriteFile("ca.pem", System.Text.Encoding.ASCII.GetBytes(certificates.AuthorityPem));
        var (runner, http) = await LlmTransportTests.StackAsync(
            database, LlmProvider.Anthropic, new Uri($"https://localhost:{server.Port}"), new() { ["SSL_CERT_FILE"] = bundle, ["ANTHROPIC_API_KEY"] = "k" });
        using var _ = http;

        var result = await runner.RunAsync(Call, Input, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
    }

    // R-SEC-16, DECISIONS P2-25: the bundle is read with a limit of 1 MiB.
    [Fact]
    public async Task SslCertFile_JustOverOneMebibyte_IsRefused()
    {
        using var certificates = new TestCertificates();
        var pem = System.Text.Encoding.ASCII.GetBytes(certificates.AuthorityPem);
        var padded = new byte[LlmLimits.MaxCertificateBundleBytes + 1];
        Array.Fill(padded, (byte)'\n');
        pem.CopyTo(padded, 0);
        var bundle = WriteFile("big.pem", padded);

        var result = await new LlmNetworkSettingsReader(new FakeEnvironment(new() { ["SSL_CERT_FILE"] = bundle })).ReadAsync(TimeSpan.FromSeconds(1), Token);

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.DoesNotContain(bundle, result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SslCertFile_AtTheLimit_IsRead()
    {
        using var certificates = new TestCertificates();
        var pem = System.Text.Encoding.ASCII.GetBytes(certificates.AuthorityPem);
        var padded = new byte[LlmLimits.MaxCertificateBundleBytes];
        Array.Fill(padded, (byte)'\n');
        pem.CopyTo(padded, 0);

        var result = await new LlmNetworkSettingsReader(new FakeEnvironment(new() { ["SSL_CERT_FILE"] = WriteFile("max.pem", padded) })).ReadAsync(TimeSpan.FromSeconds(1), Token);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value.ExtraRoots!);
    }

    [Theory]
    [InlineData("not a certificate")]
    [InlineData("")]
    public async Task SslCertFile_WithoutAPemCertificate_IsRefused(string text)
    {
        var path = WriteFile("bad.pem", System.Text.Encoding.ASCII.GetBytes(text));

        var result = await new LlmNetworkSettingsReader(new FakeEnvironment(new() { ["SSL_CERT_FILE"] = path })).ReadAsync(TimeSpan.FromSeconds(1), Token);

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }

    [Fact]
    public async Task SslCertFile_ThatDoesNotExist_IsRefused()
    {
        var result = await new LlmNetworkSettingsReader(new FakeEnvironment(new() { ["SSL_CERT_FILE"] = Path.Combine(folder, "missing.pem") }))
            .ReadAsync(TimeSpan.FromSeconds(1), Token);

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }

    // R-ERR-5: a proxy URL can carry a password; a bad one is refused without echoing it.
    [Theory]
    [InlineData("ftp://user:s3cret@proxy.example:21")]
    [InlineData("http://user:s3cret@:8080")]
    public async Task ABadProxyUrl_IsRefused_WithoutEchoingIt(string proxy)
    {
        var result = await new LlmNetworkSettingsReader(new FakeEnvironment(new() { ["HTTPS_PROXY"] = proxy })).ReadAsync(TimeSpan.FromSeconds(1), Token);

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.DoesNotContain("s3cret", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoVariables_MeanNoProxyAndNoExtraAuthorities()
    {
        var result = await new LlmNetworkSettingsReader(new FakeEnvironment([])).ReadAsync(TimeSpan.FromSeconds(3), Token);

        Assert.Equal(new LlmNetworkSettings(null, null, TimeSpan.FromSeconds(3)), result.Value);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}
