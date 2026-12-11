using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Core.Redaction;

namespace Tenet.Agent.Clustering;

/// <summary>
/// Call C2, "state and cluster a correction" (SPEC.md §7.4, §9): small tier, effort low (§9.1 item 5), and the
/// validation of DECISIONS P2-31 (d) over the cluster ids shown in that request (R-LLM-2).
/// </summary>
public static class C2Call
{
    /// <summary>The call id, also the prompt file's name.</summary>
    public const string CallId = "C2";

    /// <summary>The most characters a rule statement may have, as stored.</summary>
    public const int MaxStatementLength = 200;

    private const int MaxOutputTokens = 512;

    /// <summary>The call for one request that showed the clusters <paramref name="shownClusterIds"/>.</summary>
    public static LlmCall<C2Output> For(IReadOnlySet<long> shownClusterIds, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(shownClusterIds);
        ArgumentNullException.ThrowIfNull(redactor);
        return new LlmCall<C2Output>(
            CallId,
            LlmTier.Small,
            MaxOutputTokens,
            ReasoningEffort.Low,
            C2OutputJsonContext.Default.C2Output,
            output => IsValid(output, shownClusterIds, redactor));
    }

    /// <summary>
    /// The statement as it is stored: trimmed, then redacted (R-SEC-1). Validation checks this value, so redaction can
    /// never make a stored statement longer than <see cref="MaxStatementLength"/>.
    /// </summary>
    public static Redacted<string> StoredStatement(C2Output output, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(redactor);
        return redactor.Redact(output.RuleStatement.Trim());
    }

    /// <summary>
    /// True when the stored statement (<see cref="StoredStatement"/>) is not empty, holds no line break and has at most
    /// <see cref="MaxStatementLength"/> characters, and the cluster id is null or one of <paramref name="shownClusterIds"/>.
    /// </summary>
    public static bool IsValid(C2Output output, IReadOnlySet<long> shownClusterIds, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(shownClusterIds);
        ArgumentNullException.ThrowIfNull(redactor);

        if (string.IsNullOrWhiteSpace(output.RuleStatement))
        {
            return false;
        }

        var stored = StoredStatement(output, redactor).Value;
        return !string.IsNullOrWhiteSpace(stored)
            && stored.Length <= MaxStatementLength
            && stored.IndexOfAny(['\n', '\r', '\u0085', '\u2028', '\u2029']) < 0
            && (output.ClusterId is not { } id || shownClusterIds.Contains(id));
    }
}
