using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;

namespace Tenet.Agent.Generation;

/// <summary>
/// Call C4, "write the ast-grep rule" (SPEC.md §7.5, §9, §9.1 item 5; DECISIONS P3-5 e, f): strong tier, at most 2,048
/// output tokens; the first attempt runs at effort medium and every retry at high, never extra high. Its output is valid
/// when the rule object is not empty and at most <see cref="MaxRuleObjectLength"/> characters (R-LLM-2); whether it
/// loads as a rule is the first step of the validation ladder.
/// </summary>
public static class C4Call
{
    /// <summary>The call id, also the prompt file's name.</summary>
    public const string CallId = "C4";

    /// <summary>The longest rule object, in characters (DECISIONS P3-2 h).</summary>
    public const int MaxRuleObjectLength = 12_000;

    private const int MaxOutputTokens = 2048;

    /// <summary>The call for attempt <paramref name="attempt"/>, counted from 1.</summary>
    public static LlmCall<C4Output> ForAttempt(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        return Call(attempt == 1 ? ReasoningEffort.Medium : ReasoningEffort.High);
    }

    /// <summary>True when the rule object is not empty and at most <see cref="MaxRuleObjectLength"/> characters.</summary>
    public static bool IsValid(C4Output output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return !string.IsNullOrWhiteSpace(output.RuleObject) && output.RuleObject.Length <= MaxRuleObjectLength;
    }

    private static LlmCall<C4Output> Call(ReasoningEffort effort) =>
        new(CallId, LlmTier.Strong, MaxOutputTokens, effort, C4OutputJsonContext.Default.C4Output, IsValid, EmptyReplyFails: true);
}
