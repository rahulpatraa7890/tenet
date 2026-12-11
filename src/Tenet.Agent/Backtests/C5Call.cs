using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;

namespace Tenet.Agent.Backtests;

/// <summary>
/// Call C5 of SPEC.md §9, "judge a borderline backtest hit": the small model, at most 256 output tokens, effort low
/// (§9.1 item 5), and the validation of its output (R-LLM-2; DECISIONS P3-6 (h)). The runner redacts the reply before it
/// is parsed, so the reason checked here is the one stored.
/// </summary>
internal static class C5Call
{
    /// <summary>The call id, also the prompt file's name (R-LLM-3).</summary>
    public const string Id = "C5";

    /// <summary>The longest reason accepted, after trimming.</summary>
    public const int MaxReasonLength = 200;

    // A reason is one line: none of these may occur in it.
    private const string LineBreaks = "\r\n\u0085\u2028\u2029";

    /// <summary>The call.</summary>
    public static LlmCall<C5Output> Call { get; } = new(
        Id, LlmTier.Small, MaxOutputTokens: 256, ReasoningEffort.Low, C5OutputJsonContext.Default.C5Output, IsValid);

    /// <summary>The reason as it is kept: trimmed.</summary>
    public static string Reason(C5Output output) => output.Reason.Trim();

    private static bool IsValid(C5Output output)
    {
        var reason = Reason(output);
        return reason.Length is > 0 and <= MaxReasonLength && reason.AsSpan().IndexOfAny(LineBreaks) < 0;
    }
}
