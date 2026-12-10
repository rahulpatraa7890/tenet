using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.AI;
using OpenAI;

using Tenet.Core.Llm;

namespace Tenet.Agent.Llm;

/// <summary>
/// The only owner of <c>HttpClient</c> (R-ARCH-4; ARCHITECTURE.md §7; DECISIONS P2-26). It builds the handler (proxy,
/// <c>NO_PROXY</c>, the extra certificate authorities, no redirects), the OpenAI client on it with the size-limiting
/// handler, and is the Anthropic transport with its own bounded read. Exempt from RS0030 by its own
/// <c>.editorconfig</c> entry (R-ARCH-9).
/// </summary>
public sealed class LlmHttpClientFactory : IAnthropicTransport, IOpenAiChatClientFactory, IDisposable
{
    private readonly SocketsHttpHandler handler;
    private readonly HttpClient anthropic;
    private readonly HttpClient openAi;
    private readonly TimeSpan requestTimeout;

    /// <summary>Creates the HTTP stack for <paramref name="settings"/>.</summary>
    public LlmHttpClientFactory(LlmNetworkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        requestTimeout = settings.RequestTimeout;

        // No redirects: a redirect could carry the API key header to another host.
        handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            UseProxy = settings.Proxy is not null,
            Proxy = settings.Proxy,
        };
        if (settings.ExtraRoots is { } roots)
        {
            handler.SslOptions.RemoteCertificateValidationCallback =
                (_, certificate, chain, errors) => CertificateBundleTrust.Accepts(certificate, chain, errors, roots);
        }

        anthropic = new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        openAi = new HttpClient(new ResponseSizeLimitHandler(handler), disposeHandler: false) { Timeout = requestTimeout };
    }

    /// <inheritdoc />
    public IChatClient Create(Uri endpoint, string apiKey, string model)
    {
        var options = new OpenAIClientOptions
        {
            Endpoint = endpoint,
            Transport = new HttpClientPipelineTransport(openAi),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = requestTimeout,
        };
        return new OpenAiReplyShapeGuard(new OpenAIClient(new ApiKeyCredential(apiKey), options).GetChatClient(model).AsIChatClient());
    }

    /// <inheritdoc />
    public async Task<AnthropicHttpResponse> PostAsync(
        Uri url, IReadOnlyList<KeyValuePair<string, string>> headers, byte[] jsonBody, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(headers);

        // One limit for the whole exchange, body included; HttpClient's own timeout ends with the headers.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(requestTimeout);

        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(jsonBody) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await anthropic.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var body = await BoundedRead.ReadAsync(stream, LlmLimits.MaxResponseBytes, timeout.Token).ConfigureAwait(false)
            ?? throw new LlmResponseTooLargeException();
        return new AnthropicHttpResponse((int)response.StatusCode, body);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        anthropic.Dispose();
        openAi.Dispose();
        handler.Dispose();
    }
}
