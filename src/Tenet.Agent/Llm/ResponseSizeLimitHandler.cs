namespace Tenet.Agent.Llm;

/// <summary>
/// Reads each response body of the OpenAI client's transport with the 1 MiB limit, enforced while reading, and hands
/// the client the buffered body (R-SEC-16; DECISIONS P2-25). A longer body throws <see cref="LlmResponseTooLargeException"/>.
/// </summary>
internal sealed class ResponseSizeLimitHandler : DelegatingHandler
{
    public ResponseSizeLimitHandler(HttpMessageHandler inner)
        : base(inner)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var original = response.Content;
        byte[]? body;
        await using (var stream = await original.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        {
            body = await BoundedRead.ReadAsync(stream, LlmLimits.MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        }

        if (body is null)
        {
            response.Dispose();
            throw new LlmResponseTooLargeException();
        }

        var buffered = new ByteArrayContent(body);
        foreach (var header in original.Headers.Where(header => !string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase)))
        {
            buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        response.Content = buffered;
        original.Dispose();
        return response;
    }
}
