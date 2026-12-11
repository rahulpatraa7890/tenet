using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;

namespace Tenet.Agent.Corrections;

/// <summary>
/// Call C1 of SPEC.md §9: the small model, at most 256 output tokens, effort low (§9.1 item 5), and the validation of
/// its output (R-LLM-2; DECISIONS P2-30 (g)). The "yes" threshold is a fixed constant, not a config key (P2-16).
/// </summary>
internal static class C1Call
{
    /// <summary>The call id, also the prompt file's name (R-LLM-3).</summary>
    public const string Id = "C1";

    /// <summary>The longest rule statement accepted.</summary>
    public const int MaxRuleStatementLength = 300;

    /// <summary>The lowest confidence of a "yes" (SPEC.md §7.3).</summary>
    public const double MinConfidence = 0.5;

    // A rule statement is one line: none of these may occur in it.
    private const string LineBreaks = "\r\n\u0085\u2028\u2029";

    /// <summary>The call.</summary>
    public static LlmCall<C1Output> Call { get; } = new(
        Id, LlmTier.Small, MaxOutputTokens: 256, ReasoningEffort.Low, C1OutputJsonContext.Default.C1Output, IsValid);

    /// <summary>True when <paramref name="output"/> is a "yes": a correction with a statement and enough confidence.</summary>
    public static bool IsYes(C1Output output) =>
        output.IsCorrection && !string.IsNullOrWhiteSpace(output.RuleStatement) && output.Confidence >= MinConfidence;

    private static bool IsValid(C1Output output) =>
        double.IsFinite(output.Confidence)
        && output.Confidence is >= 0 and <= 1
        && (output.RuleStatement is null || IsOneShortLine(output.RuleStatement));

    private static bool IsOneShortLine(string statement) =>
        statement.Length <= MaxRuleStatementLength
        && statement.AsSpan().IndexOfAny(LineBreaks) < 0;
}
