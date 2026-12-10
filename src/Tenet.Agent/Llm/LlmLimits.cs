namespace Tenet.Agent.Llm;

/// <summary>The fixed limits of the LLM path (R-SEC-16; SPEC.md §5.1, §7.13; DECISIONS P2-25).</summary>
public static class LlmLimits
{
    /// <summary>An LLM HTTP response body is read up to 1 MiB; a longer one is an invalid output.</summary>
    public const int MaxResponseBytes = 1024 * 1024;

    /// <summary>The <c>SSL_CERT_FILE</c> bundle is read up to 1 MiB.</summary>
    public const int MaxCertificateBundleBytes = 1024 * 1024;

    /// <summary>An output that fails validation is retried at most twice, then recorded as a failure (R-LLM-2).</summary>
    public const int MaxInvalidOutputRetries = 2;

    /// <summary>A transient HTTP failure (429, 5xx) is retried at most twice; all of it counts as one call (DECISIONS P2-19).</summary>
    public const int MaxTransientRetries = 2;
}
