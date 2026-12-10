using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace Tenet.Agent.Llm;

/// <summary>
/// How Tenet reaches the LLM endpoint (SPEC.md §5.1): the proxy, the extra certificate authorities of
/// <c>SSL_CERT_FILE</c> (trusted beside the operating system's store), and the time limit of one request (R-PERF-4).
/// </summary>
/// <param name="Proxy">The proxy from <c>HTTPS_PROXY</c> and <c>NO_PROXY</c>, or null for none.</param>
/// <param name="ExtraRoots">The certificates of <c>SSL_CERT_FILE</c>, or null when it is not set.</param>
/// <param name="RequestTimeout">The time limit of one HTTP request.</param>
public sealed record LlmNetworkSettings(IWebProxy? Proxy, X509Certificate2Collection? ExtraRoots, TimeSpan RequestTimeout);
