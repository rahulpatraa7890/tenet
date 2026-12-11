using System.Net;

namespace Tenet.Agent.Llm;

/// <summary>
/// The proxy of <c>HTTPS_PROXY</c> for https endpoints, bypassed for the hosts of <c>NO_PROXY</c> (SPEC.md §5.1).
/// <c>NO_PROXY</c> is a comma-separated list: <c>*</c> bypasses every host; any other entry, with or without a leading
/// <c>.</c> or <c>*.</c> and a port, matches that host and its subdomains. An http endpoint never uses the proxy.
/// </summary>
internal sealed class EnvironmentProxy : IWebProxy
{
    private readonly Uri proxy;
    private readonly string[] bypass;

    public EnvironmentProxy(Uri proxy, IReadOnlyList<string> noProxy, ICredentials? credentials)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        ArgumentNullException.ThrowIfNull(noProxy);

        this.proxy = proxy;
        bypass = [.. noProxy.Select(Normalise).Where(entry => entry.Length > 0)];
        Credentials = credentials;
    }

    public ICredentials? Credentials { get; set; }

    public Uri? GetProxy(Uri destination) => IsBypassed(destination) ? null : proxy;

    public bool IsBypassed(Uri host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!string.Equals(host.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var name = host.IdnHost.TrimEnd('.').ToLowerInvariant();
        return bypass.Any(entry =>
            entry == "*"
            || string.Equals(name, entry, StringComparison.Ordinal)
            || name.EndsWith("." + entry, StringComparison.Ordinal));
    }

    // "*.example.com", ".example.com" and "example.com:443" all mean example.com; an IPv6 literal keeps its colons.
    private static string Normalise(string entry)
    {
        var text = entry.Trim().ToLowerInvariant();
        if (text.StartsWith("*.", StringComparison.Ordinal))
        {
            text = text[2..];
        }

        text = text.TrimStart('.');
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']', StringComparison.Ordinal);
            return close > 0 ? text[1..close] : text;
        }

        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0 && text.IndexOf(':', colon + 1) < 0)
        {
            text = text[..colon];
        }

        return text.TrimEnd('.');
    }
}
