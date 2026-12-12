using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;

namespace Tenet.Agent.Llm;

/// <summary>
/// One call of SPEC.md §9: its id (also the prompt file's name), tier, output limit, effort, typed output record and
/// validator (R-LLM-2). <paramref name="IsValid"/> runs on a parsed record; false makes the output invalid.
/// </summary>
/// <param name="CallId">The call id, such as <c>C1</c>.</param>
/// <param name="Tier">Which model tier answers it.</param>
/// <param name="MaxOutputTokens">The most output tokens the model may write.</param>
/// <param name="Effort">The effort to send where the provider supports it (SPEC.md §9.1 item 5), or null for none.</param>
/// <param name="Output">The source-generated JSON type of the output record (R-AOT-3).</param>
/// <param name="IsValid">The validation of a parsed output.</param>
/// <param name="EmptyReplyFails">
/// When true, an empty or blank reply is a failed request (LlmRequestFailed, not retried) rather than an invalid output;
/// C3 and C4 set it (DECISIONS P3-5 g), C1 and C2 keep the default.
/// </param>
public sealed record LlmCall<T>(
    string CallId,
    LlmTier Tier,
    int MaxOutputTokens,
    ReasoningEffort? Effort,
    JsonTypeInfo<T> Output,
    Func<T, bool> IsValid,
    bool EmptyReplyFails = false)
    where T : class;
