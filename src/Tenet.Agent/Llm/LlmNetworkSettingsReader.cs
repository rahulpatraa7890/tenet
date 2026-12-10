using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Agent.Llm;

/// <summary>
/// Reads <c>HTTPS_PROXY</c>, <c>NO_PROXY</c> and <c>SSL_CERT_FILE</c> (upper case, else lower case) into
/// <see cref="LlmNetworkSettings"/> (SPEC.md §5.1). The certificate bundle is read with a limit of 1 MiB (DECISIONS
/// P2-25). Messages never echo a value: a proxy URL can carry a password (R-ERR-5).
/// </summary>
public sealed class LlmNetworkSettingsReader
{
    private readonly IEnvironmentVariables environment;

    /// <summary>Creates a reader of <paramref name="environment"/>.</summary>
    public LlmNetworkSettingsReader(IEnvironmentVariables environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        this.environment = environment;
    }

    /// <summary>The settings, with <paramref name="requestTimeout"/> as the limit of one request; ConfigInvalid when a variable is unusable.</summary>
    public async Task<Result<LlmNetworkSettings>> ReadAsync(TimeSpan requestTimeout, CancellationToken cancellationToken)
    {
        var proxy = ReadProxy();
        if (!proxy.IsSuccess)
        {
            return Result<LlmNetworkSettings>.Failure(proxy.Error);
        }

        var roots = await ReadRootsAsync(cancellationToken).ConfigureAwait(false);
        return roots.IsSuccess
            ? Result<LlmNetworkSettings>.Success(new LlmNetworkSettings(proxy.Value, roots.Value, requestTimeout))
            : Result<LlmNetworkSettings>.Failure(roots.Error);
    }

    private string? Read(string name)
    {
        var value = environment.Get(name);
        value = string.IsNullOrWhiteSpace(value) ? environment.Get(name.ToLowerInvariant()) : value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private Result<IWebProxy?> ReadProxy()
    {
        if (Read("HTTPS_PROXY") is not { } text)
        {
            return Result<IWebProxy?>.Success(null);
        }

        var withScheme = text.Contains("://", StringComparison.Ordinal) ? text : "http://" + text;
        if (!Uri.TryCreate(withScheme, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0)
        {
            return Result<IWebProxy?>.Failure(Invalid("HTTPS_PROXY is not an http or https proxy URL."));
        }

        var noProxy = (Read("NO_PROXY") ?? string.Empty).Split(',');
        var address = new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty }.Uri;
        return Result<IWebProxy?>.Success(new EnvironmentProxy(address, noProxy, Credentials(uri)));
    }

    private static NetworkCredential? Credentials(Uri proxy)
    {
        if (proxy.UserInfo.Length == 0)
        {
            return null;
        }

        var parts = proxy.UserInfo.Split(':', 2);
        return new NetworkCredential(Uri.UnescapeDataString(parts[0]), parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty);
    }

    private async Task<Result<X509Certificate2Collection?>> ReadRootsAsync(CancellationToken cancellationToken)
    {
        if (Read("SSL_CERT_FILE") is not { } path)
        {
            return Result<X509Certificate2Collection?>.Success(null);
        }

        byte[]? bytes;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            bytes = await BoundedRead.ReadAsync(stream, LlmLimits.MaxCertificateBundleBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<X509Certificate2Collection?>.Failure(Invalid("SSL_CERT_FILE names a file that cannot be read."));
        }

        if (bytes is null)
        {
            return Result<X509Certificate2Collection?>.Failure(Invalid(
                FormattableString.Invariant($"SSL_CERT_FILE is larger than {LlmLimits.MaxCertificateBundleBytes} bytes, which no certificate bundle needs.")));
        }

        var roots = new X509Certificate2Collection();
        try
        {
            roots.ImportFromPem(Encoding.UTF8.GetString(bytes));
        }
        catch (CryptographicException)
        {
            return Result<X509Certificate2Collection?>.Failure(Invalid("SSL_CERT_FILE holds a certificate that cannot be read."));
        }

        return roots.Count > 0
            ? Result<X509Certificate2Collection?>.Success(roots)
            : Result<X509Certificate2Collection?>.Failure(Invalid("SSL_CERT_FILE holds no PEM certificate."));
    }

    private static Error Invalid(string message) => new(ErrorCode.ConfigInvalid, message);
}
